using SimpleAgent.Models.Tasks;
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
using SimpleAgent.OpenAI;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class WorkTestsBudgets : WorkTestBase
{
    [Fact]
    public void TruncatedHistoryCannotResetAPreviouslyChargedBudget()
    {
        var row = new WorkRequest { Number = 1, Step = 1, Total = 6, Duration = TimeSpan.Zero };
        var task = new WorkItem
        {
            Name = "paid",
            Goal = "Run",
            Provider = "local",
            Model = "m",
            Limits = new WorkOptions { MaxTokens = 7 },
            Policy = WorkExecutionPolicy.Capture(new RunOptions()),
            Requests = 1,
            Tokens = 6,
            Timeline = [row]
        };
        var body = JsonNode.Parse(WorkSnapshotCodec.Encode(task))!.AsObject();
        Assert.Equal(1, WorkSnapshotCodec.Decode(body.ToJsonString(), task.Name, 2).Budget.Tokens);
        body["Timeline"] = new JsonArray();
        body["Tokens"] = 0;
        Assert.Throws<InvalidDataException>(() => WorkSnapshotCodec.Decode(body.ToJsonString(), task.Name, 2));
        Assert.Throws<InvalidDataException>(() => WorkInvariants.Validate(task with
        {
            MissingUsage = true,
            Timeline = [row with { Total = -3 }]
        }));
        body.Remove("SchemaVersion");
        body["Tokens"] = 6;
        var legacy = WorkSnapshotCodec.Decode(body.ToJsonString(), task.Name, 0);
        Assert.Equal(1, WorkSnapshotCodec.Decode(WorkSnapshotCodec.Encode(legacy), task.Name, 2).Budget.Tokens);
    }

    [Fact]
    public void EstimatesRequireReproducibleChargesAtTheSavedRates()
    {
        var rates = new WorkOptions { InputUsdPerMillion = 2, OutputUsdPerMillion = 3 };
        var row = new WorkRequest
        {
            Number = 1,
            Step = 3,
            Duration = TimeSpan.Zero,
            Total = 3,
            Input = 1,
            Output = 2,
            EstimatedUsd = rates.Estimate(1, 2, 3)
        };
        var item = new WorkItem
        {
            Name = "cost",
            Goal = "Test",
            Model = "m",
            Provider = "local",
            Limits = rates,
            State = WorkState.Paused,
            Steps = ["replanned"],
            Requests = 1,
            Tokens = 3
        };
        WorkItem Read(WorkRequest entry) => WorkSnapshotCodec.Decode(
            System.Text.Json.JsonSerializer.Serialize(item with { Timeline = [entry] }), item.Name);
        Assert.Equal(0.000008m, Read(row).EstimatedUsd);
        Assert.Null(Read(row with { EstimatedUsd = null, Output = null }).EstimatedUsd);
        Assert.Throws<InvalidDataException>(() => Read(row with { Step = 99 }));
        Assert.Throws<InvalidDataException>(() => Read(row with { EstimatedUsd = -123 }));
        Assert.Throws<InvalidDataException>(() => Read(row with { EstimatedUsd = 5 }));
        Assert.Throws<InvalidDataException>(() => Read(row with { Input = null }));
    }

    [Fact]
    public void WorkSetupKeepsAnIndependentCopyOfBothInputGroups()
    {
        string[] paths = ["first", "second"];
        var setup = new WorkSetup { Files = paths, Knowledge = paths };
        paths[0] = "changed";
        setup.Files[1] = "replaced";
        setup.Knowledge[1] = "replaced";
        Assert.Equal(["first", "second"], setup.Files);
        Assert.Equal(["first", "second"], setup.Knowledge);
    }

    [Fact]
    public void TaskEngineRejectsEachMissingDependencyBeforeStartingWork()
    {
        using var host = Build(new ScriptedHandler());
        var constructor = Assert.Single(typeof(WorkEngine).GetConstructors());
        var parameters = constructor.GetParameters();
        var services = parameters.Select(p => host.Services.GetRequiredService(p.ParameterType)).ToArray();
        foreach (var parameter in parameters)
        {
            var args = services.ToArray();
            args[parameter.Position] = null!;
            var error = Assert.Throws<System.Reflection.TargetInvocationException>(() => constructor.Invoke(args));
            Assert.Equal(parameter.Name, Assert.IsType<ArgumentNullException>(error.InnerException).ParamName);
        }
    }

    [Fact]
    public async Task ClosedWorkerOutputPreservesDispatchAndSettlementAsync()
    {
        var handler = new ScriptedHandler(PLAN, Complete("one", Message("First")), Complete("two", Message("Done")));
        using var host = Build(handler, 3);
        await host.StartAsync();
        var store = host.Services.GetRequiredService<IWorkStore>();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        await engine.StartAsync("notify", "Report", [], false, true, null, default);
        store.Schedule(new WorkSchedule("notify", DateTimeOffset.UtcNow.AddMinutes(-1), "once", 1));
        var logger = new RecordingLogger<ScheduleWorker>();
        var output = new StringWriter();
        output.Dispose();
        using var worker = new ScheduleWorker(store, engine, logger, TimeProvider.System,
            new SimpleAgent.Terminal.ConsoleScheduleObserver(output, output));

        Assert.True(await worker.DispatchAsync(default));
        Assert.False(await worker.DispatchAsync(default));
        Assert.Empty(store.Schedules());
        var run = Assert.Single(store.List(), entry => entry.ScheduledBy == "notify");
        Assert.Equal(WorkState.Completed, run.State);
        Assert.Equal(2, run.Requests);
        Assert.Equal(2, logger.Messages.Count);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_root.FullName, "tasks-v1.sqlite"),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ConnectionString);
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = "SELECT calls FROM reservations WHERE name = $name";
        query.Parameters.AddWithValue("$name", run.Name);
        Assert.Equal((long)run.Requests, query.ExecuteScalar());
        await host.StopAsync();
    }

    [Fact]
    public async Task WorkerDispatchesAFrozenPlanIndependentlyOfChatAsync()
    {
        var handler = new ScriptedHandler(PLAN, Complete("one", Message("First")), Complete("two", Message("Done")));
        using var host = Build(handler);
        await host.StartAsync();
        var store = host.Services.GetRequiredService<IWorkStore>();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        await engine.StartAsync("morning", "Report", [], false, true, null, default);
        store.Schedule(new WorkSchedule("morning", DateTimeOffset.UtcNow.AddMinutes(-1), "once", 1));
        store.Edit("morning", ["Changed"]);
        using var worker = ActivatorUtilities.CreateInstance<ScheduleWorker>(host.Services, TimeProvider.System);
        Assert.True(await worker.DispatchAsync(default));
        Assert.False(await worker.DispatchAsync(default));
        var copy = store.List().Single(entry => entry.ScheduledBy == "morning");
        Assert.Equal(WorkState.Completed, copy.State);
        Assert.Equal(2, copy.Requests);
        Assert.Equal("Done", copy.Results[^1]);
        Assert.Equal(WorkState.Paused, store.Get("morning").State);
        await host.StopAsync();
    }

    [Fact]
    public async Task PlanningEditingAndResumePreserveReceiptsAcrossHostsAsync()
    {
        var scripted = new ScriptedHandler(PLAN, Complete("one", Message("Evidence 42")));
        using var host = Build(scripted);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var store = host.Services.GetRequiredService<IWorkStore>();
        var planned = await engine.StartAsync("guide", "Check totals", [], false, true, null, default);
        Assert.Equal(WorkState.Paused, planned.State);
        Assert.Equal(2, planned.Steps.Length);
        Assert.Single(scripted.Requests);
        var paused = await engine.ContinueAsync("guide", false, item =>
        {
            if (item.Requests == 2 && item.State == WorkState.Running && item.Results.Length == 0)
            {
                store.Pause(item.Name);
            }
        }, default);
        Assert.Equal(WorkState.Paused, paused.State);
        Assert.Equal("Evidence 42", Assert.Single(paused.Results));
        Assert.DoesNotContain("web_search", scripted.Requests[1].GetProperty("tools").GetRawText());
        Assert.DoesNotContain("write_report", scripted.Requests[1].ToString());
        var changed = store.Edit("guide", ["Produce the summary"]);
        Assert.Equal(["Compute", "Produce the summary"], changed.Steps.ToArray());
        await host.StopAsync();
        var next = new ScriptedHandler(Complete("two", Message("Final 42")));
        using var resumed = Build(next);
        await resumed.StartAsync();
        var other = resumed.Services.GetRequiredService<IWorkEngine>();
        var result = await other.ContinueAsync("guide", false, null, default);
        Assert.Equal(WorkState.Completed, result.State);
        Assert.Equal(3, result.Requests);
        Assert.Equal(21, result.Tokens);
        Assert.Contains("Evidence 42", Assert.Single(next.Requests).ToString());
        Assert.Equal(["Evidence 42", "Final 42"], result.Results.ToArray());
        await Assert.ThrowsAsync<InvalidOperationException>(() => other.ContinueAsync("guide", false, null, default));
        Assert.Single(next.Requests);
        await resumed.StopAsync();
    }

    [Theory]
    [InlineData(3, 1, false)]
    [InlineData(1, 3, false)]
    [InlineData(3, 1, true)]
    [InlineData(1, 3, true)]
    public async Task RestartNeverWidensRequestBudgetAsync(int saved, int current, bool replan)
    {
        using var first = Build(new ScriptedHandler(PLAN), saved);
        await first.StartAsync();
        await first.Services.GetRequiredService<IWorkEngine>()
            .StartAsync("bounded", "Goal", [], false, true, null, default);
        await first.StopAsync();

        var replies = new ScriptedHandler(PLAN);
        using var next = Build(replies, current);
        await next.StartAsync();
        var engine = next.Services.GetRequiredService<IWorkEngine>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => replan
            ? engine.ReplanAsync("bounded", null, default)
            : engine.ContinueAsync("bounded", false, null, default));
        Assert.Empty(replies.Requests);
        var item = next.Services.GetRequiredService<IWorkStore>().Get("bounded");
        Assert.Equal(1, item.Limits.MaxRequests);
        Assert.Equal(1, item.Requests);
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ContinueAsync("bounded", true, null, default));
        Assert.Empty(replies.Requests);
        await next.StopAsync();
    }

    [Theory]
    [InlineData(1, 4)]
    [InlineData(4, 1)]
    public async Task RestartNeverWidensStepTurnsAsync(int saved, int current)
    {
        using var first = WorkFixture.Create(_root.FullName, new ScriptedHandler(PLAN),
            run: new RunOptions { MaxTurns = saved });
        await first.StartAsync();
        await first.Services.GetRequiredService<IWorkEngine>()
            .StartAsync("turns", "Goal", [], false, true, null, default);
        await first.StopAsync();
        var replies = new ScriptedHandler(Calculate(), Complete("next", Message("Done")));
        using var next = WorkFixture.Create(_root.FullName, replies, run: new RunOptions { MaxTurns = current });
        await next.StartAsync();
        await Assert.ThrowsAsync<TurnLimitExceededException>(() => next.Services.GetRequiredService<IWorkEngine>()
            .ContinueAsync("turns", false, null, default));
        Assert.Single(replies.Requests);
        Assert.Equal(1, next.Services.GetRequiredService<IWorkStore>().Get("turns").Policy!.MaxTurns);
        await next.StopAsync();
    }

    [Fact]
    public void DispatchReservesOnlyTheTighterLimitsAndPreservesSavedRates()
    {
        var original = new WorkOptions { Root = _root.FullName, InputUsdPerMillion = 2, OutputUsdPerMillion = 3 };
        using var storeServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(original))).BuildServiceProvider();
        var store = storeServices.GetRequiredService<IWorkStore>();
        var repository = storeServices.GetRequiredService<IWorkRepository>();
        var now = DateTimeOffset.UtcNow;
        repository.Create(new WorkItem
        {
            Name = "cap",
            Goal = "Run",
            Provider = "local",
            Model = "m",
            State = WorkState.Paused,
            Steps = ["Read"],
            Policy = WorkExecutionPolicy.Capture(new()),
            Limits = original
        });
        store.Schedule(new WorkSchedule("cap", now, "once", 1));
        var current = new WorkOptions
        {
            Root = _root.FullName,
            DailyRequests = 2,
            MaxRequests = 2,
            MaxMinutes = 3,
            MaxParallelism = 1,
            MaxTokens = 55,
            MaxTools = 4
        };
        using var workerServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(current))).BuildServiceProvider();
        var worker = workerServices.GetRequiredService<IWorkDispatcher>();
        var run = worker.Take(now)!;
        Assert.Equal(2, run.Budget.Requests);
        Assert.Equal(3, run.Limits.MaxMinutes);
        Assert.Equal(1, run.Limits.MaxParallelism);
        Assert.Equal(55, run.Budget.Tokens);
        Assert.Equal(4, run.Budget.Tools);
        Assert.Equal(2, run.Limits.InputUsdPerMillion);
        Assert.Equal(original.MaxRequests, store.Get("cap").Limits.MaxRequests);
    }

    [Fact]
    public async Task EnforcesSavedBudgetAndExclusiveExecutionAsync()
    {
        var handler = new ScriptedHandler(PLAN);
        using var host = Build(handler, 1);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var store = host.Services.GetRequiredService<IWorkStore>();
        var leases = host.Services.GetRequiredService<IWorkLease>();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.StartAsync("job", "Goal", [], false, false, null, default));
        Assert.Equal(WorkState.Failed, store.Get("job").State);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.StartAsync("job", "Other goal", [], false, false, null, default));
        using (leases.Acquire("job"))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ContinueAsync("job", true, null, default));
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ContinueAsync("job", true, null, default));
        Assert.Single(handler.Requests);
        Assert.Equal(WorkState.Cancelled, store.Cancel("job").State);
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ContinueAsync("job", false, null, default));
        await host.StopAsync();
    }

    [Fact]
    public async Task ChangedFilesStopBeforeAnotherCallAndExportRequiresFreshPathAsync()
    {
        string file = Path.Combine(_root.FullName, "data.txt");
        await File.WriteAllTextAsync(file, "Original");
        var handler = new ScriptedHandler(PLAN, Complete("done", Message("Ready")));
        using var host = Build(handler);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var store = host.Services.GetRequiredService<IWorkStore>();
        await engine.StartAsync("job", "Review", [file], false, true, null, default);
        await File.WriteAllTextAsync(file, "Edited");
        await Assert.ThrowsAsync<InvalidDataException>(() => engine.ContinueAsync("job", false, null, default));
        Assert.Single(handler.Requests);
        await File.WriteAllTextAsync(file, "Original");
        store.Edit("job", ["Summarize"]);
        await engine.ContinueAsync("job", false, null, default);
        string output = Path.Combine(_root.FullName, "report.md");
        var export = Command.Parse(["task", "export", "job", output]).Work!;
        await export.ExecuteAsync(host.Services, default);
        Assert.Equal("Ready", File.ReadAllText(output));
        await Assert.ThrowsAsync<IOException>(() => export.ExecuteAsync(host.Services, default));
        await host.StopAsync();
    }

    [Fact]
    public async Task OfflineManagementWorksWithoutModelConfigurationAsync()
    {
        using var host = Composition.Build(Command.Parse(["task", "list"]), new MemoryConfigurationSource(),
            services => services.AddSingleton<IOptions<WorkOptions>>(Options.Create(
                new WorkOptions { Root = _root.FullName })));
        await host.StartAsync();
        Assert.Empty(host.Services.GetRequiredService<IWorkStore>().List());
        Assert.Null(host.Services.GetService<IWorkEngine>());
        await host.StopAsync();
    }

    [Theory]
    [InlineData("commentary", "final_answer", true)]
    [InlineData(null, null, false)]
    [InlineData("final_answer", "final_answer", false)]
    [InlineData(null, "final_answer", false)]
    [InlineData("commentary", null, false)]
    public async Task OnlyUsesExplicitFinalPlanAfterCommentaryAsync(string? first, string? last, bool valid)
    {
        var response = JsonNode.Parse(PLAN)!;
        var output = response["output"]!.AsArray();
        var final = output[0]!.DeepClone();
        final["id"] = "msg_b";
        final["phase"] = last;
        output[0]!["phase"] = first;
        output[0]!["content"]![0]!["text"] = """{"steps":["private-step"]}""";
        output.Add(final);
        var handler = new ScriptedHandler(response.ToJsonString(), PLAN.Replace("Compute", "Repair"));
        using var host = Build(handler);
        await host.StartAsync();
        var result = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("checked", "Compute", [], false, true, null, default);
        Assert.Equal(valid ? "Compute" : "Repair", result.Steps[0]);
        Assert.Equal(valid ? 1 : 2, result.Requests);
        Assert.Equal(valid ? 0 : 1, result.Repairs);
        if (!valid)
        {
            var issue = result.Timeline[0].PlanIssue!;
            Assert.Equal("plan_messages", issue.Code);
            Assert.Equal(2, issue.Messages);
            Assert.Equal(2, issue.Blocks);
            Assert.DoesNotContain("private-step", handler.Requests[1].ToString());
        }
        await host.StopAsync();
    }
}
