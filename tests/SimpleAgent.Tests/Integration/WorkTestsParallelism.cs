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
public sealed class WorkTestsParallelism : WorkTestBase
{
    [Fact]
    public void TaskLeaseMatchesSqliteCaseAndExcludesLegacyWorkers()
    {
        using var services = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var leases = services.GetRequiredService<IWorkLease>();
        var legacy = Path.Combine(_root.FullName, "job-Demo.lock");
        using (leases.Acquire("Demo"))
        using (leases.Acquire("demo"))
        {
            Assert.Throws<InvalidOperationException>(() => leases.Acquire("Demo"));
            Assert.Throws<IOException>(() => File.Open(legacy, FileMode.Open, FileAccess.ReadWrite, FileShare.None));
        }
        using (File.Open(legacy, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Throws<InvalidOperationException>(() => leases.Acquire("Demo"));
        }
        using var released = leases.Acquire("Demo");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DirectDecisionRecoversOrphanedApprovalBeforeAcceptingIt(bool approved)
    {
        using var services = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var store = services.GetRequiredService<IWorkStore>();
        var repository = services.GetRequiredService<IWorkRepository>();
        var attempt = Guid.NewGuid();
        var request = new WorkApproval(Guid.NewGuid(), "update", "{}") { Attempt = attempt };
        var task = repository.Create(new WorkItem
        {
            Name = "orphan",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            State = WorkState.Running,
            Attempt = attempt,
            Approval = request
        });
        Assert.Equal(attempt, repository.Read(task.Name).Approval?.Attempt);
        Assert.Throws<InvalidOperationException>(() => store.Decide(task.Name, request.Id, approved));
        var recovered = repository.Read(task.Name);
        Assert.Equal(WorkState.Paused, recovered.State);
        Assert.Null(recovered.Approval);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConsentIsBoundToOneLiveCallAsync(bool grant)
    {
        using var storeServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var store = storeServices.GetRequiredService<IWorkStore>();
        var repository = storeServices.GetRequiredService<IWorkRepository>();
        var leases = storeServices.GetRequiredService<IWorkLease>();
        using var lease = leases.Acquire("task");
        var item = repository.Create(new WorkItem
        {
            Name = "task",
            Goal = "Run",
            Model = "m",
            Provider = "fixture",
            Limits = new WorkOptions(),
            State = WorkState.Running
        });
        var work = new WorkExecution(repository, item, null);
        var tool = new SimpleAgent.Models.Tools.ExternalToolDefinition("update", "Update", "{}")
        { Origin = "demo/update", RequiresApproval = true };
        var channel = new WorkConsent(work, repository, [tool, tool with { Name = "remove", Destructive = true }]);
        using var limit = new CancellationTokenSource(_approvalTimeout);
        Assert.False(await channel.ApproveAsync(new(new("d"), "remove", "{}"), limit.Token));
        var pending = channel.ApproveAsync(new(new("x"), "update", """{"id":42}"""), limit.Token);
        var approval = store.Get(item.Name).Approval!;
        Assert.Equal("demo/update", approval.Tool);
        Assert.Equal("""{"id":42}""", approval.Arguments);
        Assert.Throws<InvalidOperationException>(() => store.Decide(item.Name, Guid.NewGuid(), true));
        store.Decide(item.Name, approval.Id, grant);
        Assert.Equal(grant, await pending);
        Assert.Throws<InvalidOperationException>(() => store.Decide(item.Name, approval.Id, true));
        Assert.Null(store.Get(item.Name).Approval);
    }

    [Fact]
    public async Task DirectResumeRevokesTheInterruptedApprovalAsync()
    {
        var handler = new ScriptedHandler(PLAN, Complete("a", Message("One")), Complete("b", Message("Two")));
        using var host = Build(handler);
        await host.StartAsync();
        var store = host.Services.GetRequiredService<IWorkStore>();
        var repository = host.Services.GetRequiredService<IWorkRepository>();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var plan = await engine.StartAsync("resume", "Check", [], false, true, null, default);
        var attempt = Guid.NewGuid();
        var stale = new WorkApproval(Guid.NewGuid(), "old", "{}") { Attempt = attempt };
        repository.Change(plan.Name, item => item with
        {
            State = WorkState.Running,
            Attempt = attempt,
            Approval = stale
        });
        bool accepted = false;
        var result = await engine.ContinueAsync(plan.Name, false, snapshot =>
        {
            try
            {
                store.Decide(snapshot.Name, stale.Id, true);
                accepted = true;
            }
            catch (InvalidOperationException)
            {
                // A stale request must be rejected even during the first progress notification.
            }
        }, default);
        Assert.False(accepted);
        Assert.NotEqual(attempt, result.Attempt);
        Assert.Equal(WorkState.Completed, result.State);
        Assert.Null(store.Get(plan.Name).Approval);
        await host.StopAsync();
    }

    [Fact]
    public async Task OnlyTheMatchingMcpWorkerClaimsTheFrozenPlanAsync()
    {
        using var limit = new CancellationTokenSource(_mcpTimeout);
        await using var server = ResearchMcp.Http.Program.Build(["--urls", "http://127.0.0.1:0"]);
        await server.StartAsync(limit.Token);
        var endpoint = new Uri(new Uri(Assert.Single(server.Urls)), ResearchMcp.Http.Program.MCP_PATH);
        string Config(string tool)
        {
            var path = Path.Combine(_root.FullName, tool + ".json");
            File.WriteAllText(path, JsonSerializer.Serialize(new
            {
                mcpServers = new { sample = new { url = endpoint, requireApproval = true, tools = new[] { tool } } }
            }));
            return path;
        }

        var handler = new ScriptedHandler(PLAN, PLAN,
            Complete("one", Message("One")), Complete("two", Message("Two")));
        using var host = WorkFixture.Create(_root.FullName, handler, config: Config("summarize_numbers"));
        await host.StartAsync(limit.Token);
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var store = host.Services.GetRequiredService<IWorkStore>();
        await engine.CreateAsync("tools", "Summarize", new WorkSetup { Mcp = true, PlanOnly = true },
            null, limit.Token);
        await engine.StartAsync("plain", "Explain", [], false, true, null, limit.Token);
        var due = DateTimeOffset.UtcNow.AddMinutes(-1);
        store.Schedule(new WorkSchedule("tools", due, "once", 9));
        store.Schedule(new WorkSchedule("plain", due, "once", 1));
        foreach (var config in new[] { null, Config("compare_lists") })
        {
            var replies = new ScriptedHandler(Complete("a", Message("One")), Complete("b", Message("Two")));
            using var other = WorkFixture.Create(_root.FullName, replies, config: config);
            await other.StartAsync(limit.Token);
            using var worker = ActivatorUtilities.CreateInstance<ScheduleWorker>(other.Services, TimeProvider.System);
            Assert.Equal(config is null, await worker.DispatchAsync(limit.Token));
            Assert.False(await worker.DispatchAsync(limit.Token));
            Assert.Equal(due, Assert.Single(store.Schedules()).Due);
            Assert.DoesNotContain(store.List(), item => item.ScheduledBy == "tools");
            await other.StopAsync();
        }
        using var matching = ActivatorUtilities.CreateInstance<ScheduleWorker>(host.Services, TimeProvider.System);
        Assert.True(await matching.DispatchAsync(limit.Token));
        Assert.False(await matching.DispatchAsync(limit.Token));
        Assert.Equal(WorkState.Completed, Assert.Single(store.List(), x => x.ScheduledBy == "tools").State);
        Assert.Empty(store.Schedules());
        await host.StopAsync();
    }

    [Fact]
    public async Task RunsExplicitlyApprovedLocalMcpToolInHarnessAsync()
    {
        using var limit = new CancellationTokenSource(_mcpTimeout);
        await using var server = ResearchMcp.Http.Program.Build(["--urls", "http://127.0.0.1:0"]);
        await server.StartAsync(limit.Token);
        var endpoint = new Uri(new Uri(Assert.Single(server.Urls)), ResearchMcp.Http.Program.MCP_PATH);
        string config = Path.Combine(_root.FullName, "tools.json");
        await File.WriteAllTextAsync(config, JsonSerializer.Serialize(new
        {
            mcpServers = new
            {
                sample = new
                {
                    url = endpoint,
                    requireApproval = true,
                    tools = new[] { "summarize_numbers", "compare_lists" }
                }
            }
        }));
        var handler = new ScriptedHandler(PLAN, Complete("call", Call("a", "mcp_2_sample_summarize_numbers",
            """{"values":[12,1,8,3]}""")), Complete("done", Message("done")), Complete("final", Message("summary")));
        using var host = WorkFixture.Create(_root.FullName, handler, config: config,
            run: new RunOptions { MaxExternalTools = 1 });
        await host.StartAsync();
        int decisions = 0;
        var item = await host.Services.GetRequiredService<IWorkEngine>().CreateAsync("tools", "summarize_numbers",
            new WorkSetup { Mcp = true }, snapshot =>
            {
                if (snapshot.Approval is { } approval)
                {
                    Assert.Equal("sample/summarize_numbers", approval.Tool);
                    host.Services.GetRequiredService<IWorkStore>().Decide(snapshot.Name, approval.Id, true);
                    decisions++;
                }
            }, limit.Token);
        Assert.Equal(1, decisions);
        var tools = handler.Requests[1].GetProperty("tools").GetRawText();
        Assert.Contains("_sample_summarize_numbers", tools);
        Assert.DoesNotContain("_sample_compare_lists", tools);
        Assert.Equal(WorkState.Completed, item.State);
        Assert.Contains("count", Assert.Single(item.Evidence[0].Sources).Excerpt);
        await host.StopAsync();
    }

    [Fact]
    public async Task JoinsIndependentStepsAndPreservesOrderedCheckpointsAsync()
    {
        var handler = new ScriptedHandler(PLAN, Complete("one", Message("First")),
            Complete("two", Message("Second")), Complete("last", Message("Merged")));
        using var host = Build(handler);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var store = host.Services.GetRequiredService<IWorkStore>();
        await engine.CreateAsync("multi", "collect", new WorkSetup { Parallel = true, PlanOnly = true }, null, default);
        Assert.Throws<InvalidDataException>(() => store.Edit("multi", ["read", "+ report"]));
        var plan = store.Edit("multi", ["read A", "+ read B", "merge"]);
        Assert.Equal("1 + 2 → 3", plan.Graph);
        var stopped = await engine.ContinueAsync("multi", false, item =>
        {
            if (item.Buffered.Length == 1 && item.State == WorkState.Running)
            {
                store.Pause(item.Name);
            }
        }, default);
        Assert.Equal(WorkState.Paused, stopped.State);
        Assert.Single(stopped.Results);
        Assert.Single(stopped.Buffered);
        var item = await engine.ContinueAsync("multi", false, null, default);
        Assert.Equal(WorkState.Completed, item.State);
        Assert.Equal(4, item.Requests);
        Assert.Equal(28, item.Tokens);
        Assert.Equal([1, 2, 3], item.Evidence.Select(e => e.Step).ToArray());
        Assert.Empty(item.Buffered);
        Assert.Contains("First", handler.Requests[^1].ToString());
        Assert.Contains("Second", handler.Requests[^1].ToString());
        await host.StopAsync();
    }

    [Theory]
    [InlineData(null, 5)]
    [InlineData(1, 1)]
    public async Task SimultaneousBranchesUseSeparateTimelineSlotsAsync(int? ceiling, int expected)
    {
        using var storeServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var repository = storeServices.GetRequiredService<IWorkRepository>();
        var leases = storeServices.GetRequiredService<IWorkLease>();
        using var lease = leases.Acquire("graph");
        var item = repository.Create(new WorkItem
        {
            Name = "graph",
            Goal = "Compare",
            Model = "m",
            Provider = "local",
            Steps = ["Read A", "+ Read B", "Compare"],
            Parallel = true,
            State = WorkState.Running,
            Policy = WorkExecutionPolicy.Capture(new RunOptions
            { AgentPolicies = new AgentPolicies { MaxToolCalls = ceiling } }),
            Limits = new WorkOptions { MaxRequests = 2, MaxTools = 5 }
        });
        var parent = new WorkExecution(repository, item, null);
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        using var timeout = new CancellationTokenSource(_parallelTimeout);
        await WorkGraph.GatherAsync(parent, async (child, token) =>
        {
            child.BeginRequest();
            if (Interlocked.Increment(ref started) == 2)
            {
                both.SetResult();
            }
            await both.Task.WaitAsync(token);
            child.Record(child.Number, 0, child.Number, 0, 0);
            return (child.ToolAllowance.ToString()!, new WorkEvidence { Step = child.Number!.Value });
        }, timeout.Token);
        Assert.Equal(3, parent.Item.Tokens);
        Assert.Equal(2, parent.Item.Buffered.Length);
        var snapshot = parent.Item;
        var first = snapshot.Buffered.Single(draft => draft.Evidence.Step == 1);
        Assert.Throws<InvalidDataException>(() => WorkInvariants.Validate(snapshot with { Parallel = false }));
        Assert.Throws<InvalidDataException>(() => WorkInvariants.Validate(snapshot with { Buffered = [first, first] }));
        Assert.Throws<InvalidDataException>(() => WorkInvariants.Validate(snapshot with { Results = ["done"] }));
        Assert.Throws<InvalidDataException>(() => WorkInvariants.Validate(snapshot with
        {
            Steps = ["Read A", "Read B", "+ Read C", "Compare"]
        }));
        Assert.Equal(expected, parent.Item.Buffered.Sum(draft => int.Parse(draft.Answer)));
        Assert.All(parent.Item.Timeline, row => Assert.Equal(row.Step, row.Total));
        Assert.Throws<InvalidOperationException>(() => parent.BeginRequest());
    }
}
