using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.Models.Tasks;
using SimpleAgent.OpenAI;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class WorkTestsRecovery : WorkTestBase
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfirmedSearchSpendsTheLastCallEvenWithoutTerminalOutputAsync(bool disconnected)
    {
        const string done = """
            data: {"type":"response.output_item.done","item":{"id":"ws","type":"web_search_call","status":"completed"}}
            """;
        var terminal = new
        {
            type = "response.incomplete",
            response = new
            {
                id = "turn",
                output = Array.Empty<object>(),
                incomplete_details = new { reason = "max_output_tokens" },
                usage = new { total_tokens = 5 }
            }
        };
        string stream = done + "\n\n" + (disconnected ? "" : $"data: {JsonSerializer.Serialize(terminal)}\n\n");
        var options = new RunOptions { AgentPolicies = new AgentPolicies { MaxToolCalls = 1 } };
        using (var host = WorkFixture.Create(_root.FullName, new ScriptedHandler(PLAN, stream), run: options))
        {
            await host.StartAsync();
            var engine = host.Services.GetRequiredService<IWorkEngine>();
            var run = engine.StartAsync("search", "Research", [], true, false, null, default);
            if (disconnected)
            {
                await Assert.ThrowsAsync<EndOfStreamException>(() => run);
            }
            else
            {
                await Assert.ThrowsAsync<InvalidDataException>(() => run);
            }
            await host.StopAsync();
        }

        var retry = new ScriptedHandler(Complete("first", Message("One")), Complete("last", Message("Two")));
        using var reopened = Build(retry);
        await reopened.StartAsync();
        var saved = reopened.Services.GetRequiredService<IWorkStore>().Get("search");
        Assert.Equal(1, saved.Tools);
        Assert.Equal(1, saved.Timeline[^1].Tools);
        Assert.Equal(0, saved.Budget.Tools);
        Assert.Equal(disconnected, saved.MissingUsage);
        Assert.Equal(disconnected ? 7 : 12, saved.Tokens);
        Assert.Empty(saved.Results);
        var resumed = reopened.Services.GetRequiredService<IWorkEngine>().ContinueAsync("search", true, null, default);
        if (disconnected)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => resumed);
            Assert.Empty(retry.Requests);
        }
        else
        {
            Assert.Equal(WorkState.Completed, (await resumed).State);
            Assert.Equal(2, retry.Requests.Count);
            Assert.All(retry.Requests, request => Assert.Empty(request.GetProperty("tools").EnumerateArray()));
        }
        await reopened.StopAsync();
    }

    [Fact]
    public void PersistedPlanCodesRetainTheirWireSpelling()
    {
        var error = WorkPlanIssue.Invalid(WorkPlanIssueCodes.STEP_SHAPE, "Invalid step", 1);
        Assert.Equal("step_shape", WorkPlanCodec.Issue(error).Code);
        Assert.Equal("plan_json", WorkPlanCodec.Issue(new JsonException()).Code);
        Assert.Equal("invalid_plan", WorkPlanCodec.Issue(new InvalidDataException()).Code);
    }

    [Fact]
    public void ExportPublishesOnlyTheFinalResultAndNeverReplacesIt()
    {
        using var services = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var exporter = services.GetRequiredService<IWorkResultExporter>();
        var task = new WorkItem
        {
            Name = "publish",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new(),
            State = WorkState.Completed,
            Steps = ["Read", "Answer"],
            Results = ["private", "done"]
        };
        string path = Path.Combine(_root.FullName, "answer.md");
        exporter.Export(task, path);
        Assert.Throws<IOException>(() => task.Export(path));
        Assert.Equal("done", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(_root.FullName, "*"));
    }

    [Fact]
    public async Task PlanEditsRequireTheDisplayedRevisionAsync()
    {
        using var host = Build(new ScriptedHandler(PLAN));
        await host.StartAsync();
        var store = host.Services.GetRequiredService<IWorkStore>();
        await host.Services.GetRequiredService<IWorkEngine>()
            .StartAsync("edit", "Research", [], false, true, null, default);
        var original = store.Get("edit");
        var first = store.Edit(original, ["Read"]);
        Assert.True(first.Revision > original.Revision);
        var stale = original with { Updated = first.Updated };
        Assert.Throws<InvalidOperationException>(() => store.Edit(stale, ["Overwrite"]));
        Assert.Equal("Read", Assert.Single(store.Get("edit").Steps));
        Assert.Equal("Verify", Assert.Single(store.Edit(first, ["Verify"]).Steps));
        await host.StopAsync();
    }

    [Fact]
    public async Task ReplanIncludesCompletedEvidenceAndWaitsForReviewAsync()
    {
        var scripted = new ScriptedHandler(PLAN, Complete("one", Message("Evidence 42")),
            PLAN.Replace("Compute", "Inspect"));
        using var host = Build(scripted);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var store = host.Services.GetRequiredService<IWorkStore>();
        await engine.StartAsync("guide", "Goal", [], false, false, item =>
        {
            if (item.Requests == 2 && item.State == WorkState.Running && item.Results.Length == 0)
            {
                store.Pause(item.Name);
            }
        }, default);
        var replanned = await engine.ReplanAsync("guide", null, default);
        Assert.Equal(WorkState.Paused, replanned.State);
        Assert.Equal(["Compute", "Inspect", "Explain"], replanned.Steps.ToArray());
        Assert.Equal("Evidence 42", Assert.Single(replanned.Results));
        Assert.Contains("Evidence 42", scripted.Requests[^1].ToString());
        Assert.Equal(3, scripted.Requests.Count);
        Assert.Equal(3, replanned.Requests);
        await host.StopAsync();
    }

    [Fact]
    public void RecoveryWaitsForTheExecutorLockWithoutCallingTheProvider()
    {
        using var storeServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var store = storeServices.GetRequiredService<IWorkStore>();
        var repository = storeServices.GetRequiredService<IWorkRepository>();
        var leases = storeServices.GetRequiredService<IWorkLease>();
        using (leases.Acquire("test"))
        {
            repository.Create(new WorkItem
            {
                Name = "test",
                Goal = "Test",
                Provider = "responses",
                Model = "fixture",
                Steps = ["Read", "Write"],
                Results = ["First"],
                Limits = new WorkOptions(),
                Requests = 2,
                State = WorkState.Running
            });
            Assert.Equal(WorkState.Running, Assert.Single(store.List()).State);
        }
        var interrupted = store.Get("test");
        Assert.Equal(WorkState.Paused, interrupted.State);
        Assert.True(interrupted.Interrupted);
        Assert.True((interrupted with { Error = "Localized" }).Interrupted);
        Assert.True((interrupted with { Failure = null }).Interrupted);
        Assert.False((interrupted with { Failure = null, Error = "Other" }).Interrupted);
        Assert.Equal("Interrupted", interrupted.Error);
        Assert.Equal(2, interrupted.Requests);
        Assert.Equal("First", Assert.Single(interrupted.Results));
    }

    [Fact]
    public async Task RecordsUsageAndContentFreeSpansAcrossPlanningAndToolsAsync()
    {
        using var root = new Activity("private-root").Start();
        var phases = new System.Collections.Concurrent.ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "SimpleAgent.Operations",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.TraceId == root.TraceId && activity.OperationName == "task.phase")
                {
                    phases.Enqueue(activity);
                }
            }
        };
        ActivitySource.AddActivityListener(listener);
        static string Measured(string frame) => frame.Replace("\"total_tokens\":7",
            "\"input_tokens\":5,\"output_tokens\":2,\"total_tokens\":7");
        var handler = new ScriptedHandler(PLAN, Measured(Complete("a", Call("calc",
            SimpleAgent.Models.Tools.ToolNames.CALCULATOR, """{"operation":"multiply","left":2,"right":3}"""))),
            Measured(Complete("b", Message("private receipt"))), Measured(Complete("c", Message("private answer"))));
        using var host = Build(handler, priced: true);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var item = await engine.StartAsync("private-name", "private goal", [], false, false, null, default);
        Assert.Equal(4, item.Timeline.Length);
        Assert.True(item.Timeline[0].Planning);
        Assert.Equal(1, item.Timeline[1].Tools);
        Assert.Equal(2, item.Timeline[^1].Step);
        Assert.All(item.Timeline, entry => Assert.NotNull(entry.Duration));
        Assert.Equal(0.000036m, item.EstimatedUsd);
        var saved = host.Services.GetRequiredService<IWorkStore>().Get(item.Name);
        Assert.Equal(item.EstimatedUsd, saved.EstimatedUsd);
        string stats = WorkCommand.Statistics(saved);
        Assert.DoesNotContain("private", stats);
        using var json = JsonDocument.Parse(stats);
        Assert.Equal(4, json.RootElement.GetProperty("timeline").GetArrayLength());
        Assert.Equal(3, phases.Count);
        Assert.All(phases, phase => Assert.DoesNotContain("private", string.Join(",", phase.Tags)));
        await host.StopAsync();
    }

    [Fact]
    public void EstimatesRequireCompleteUsageAndPairedRates()
    {
        Assert.False(new WorkOptions { InputUsdPerMillion = 1 }.IsValid);
        var options = new WorkOptions { InputUsdPerMillion = 1, OutputUsdPerMillion = 2 };
        Assert.Null(options.Estimate(null, 2, 7));
        Assert.Null(options.Estimate(4, 2, 7));
        Assert.Null(new WorkOptions().Estimate(5, 2, 7));
        Assert.Equal(0.000009m, options.Estimate(5, 2, 7));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task AccountsForRejectedTerminalResponsesAsync(bool reported, bool malformed)
    {
        var frame = new
        {
            type = malformed ? "response.completed" : "response.incomplete",
            response = new
            {
                id = "turn",
                output = new[] { new { type = "function_call", call_id = (string?)null } },
                incomplete_details = new { reason = "max_output_tokens" },
                usage = reported ? new { total_tokens = 13, input_tokens = 9, output_tokens = 4 } : null
            }
        };
        var scripted = new ScriptedHandler(PLAN, $"data: {JsonSerializer.Serialize(frame)}\n\n");
        using var host = Build(scripted, priced: true);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            engine.StartAsync("guide", "Goal", [], false, false, null, default));
        if (!malformed)
        {
            Assert.Contains("max_output_tokens", error.Message);
        }
        var item = host.Services.GetRequiredService<IWorkStore>().Get("guide");
        Assert.Equal(!reported, item.MissingUsage);
        Assert.Equal(reported ? 20 : 7, item.Tokens);
        Assert.Equal(2, item.Requests);
        Assert.Equal(2, item.Timeline.Length);
        Assert.Equal(reported ? 13 : (long?)null, item.Timeline[^1].Total);
        Assert.Equal(reported ? 9 : (long?)null, item.Timeline[^1].Input);
        Assert.Equal(reported ? 4 : (long?)null, item.Timeline[^1].Output);
        Assert.Empty(item.Results);
        await host.StopAsync();
    }

    [Fact]
    public async Task MissingUsageStopsWithoutFabricatingATokenChargeAsync()
    {
        var scripted = new ScriptedHandler(PLAN, Complete("one", Message("partial"))
            .Replace("\"total_tokens\":7", "\"missing\":true"));
        using var host = Build(scripted, priced: true);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            engine.StartAsync("guide", "Goal", [], false, false, null, default));
        var item = host.Services.GetRequiredService<IWorkStore>().Get("guide");
        Assert.True(item.MissingUsage);
        Assert.Equal(7, item.Tokens);
        Assert.Null(item.EstimatedUsd);
        Assert.Null(item.Timeline[^1].Total);
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ContinueAsync("guide", true, null, default));
        Assert.Equal(2, scripted.Requests.Count);
        await host.StopAsync();
    }

    [Fact]
    public async Task IncompletePricingFailsValidationBeforeLiveServicesStartAsync()
    {
        using var host = Composition.Build(Command.Parse(["task", "list"]), new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?> { ["SimpleAgent:Tasks:InputUsdPerMillion"] = "1" }
        });
        await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
    }
}
