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
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tasks;
using SimpleAgent.Models.Tools;
using SimpleAgent.OpenAI;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class WorkTests : WorkTestBase
{
    [Fact]
    public void TaskReadsAreSnapshotsOfSuccessfulSingleStepObservations()
    {
        using var host = Build(new ScriptedHandler());
        var task = new WorkItem
        {
            Name = "x",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new(),
            Route = new WorkRoute(WorkStrategy.Single, "Read the file")
        };
        var work = new WorkExecution(host.Services.GetRequiredService<IWorkRepository>(), task, null);
        var first = new ToolExecution(new(new("a"), ToolNames.READ_FILE, "{}"), "first");
        work.ToolFinished(first);
        var snapshot = work.Reads;
        work.ToolFinished(new ToolExecution(new(new("b"), ToolNames.READ_FILE, "{}"), "second"));
        Assert.Same(first, Assert.Single(snapshot));
        Assert.Equal(2, work.Reads.Length);
    }

    [Fact]
    public async Task OnlyVerifiedBytesReachTheTaskDecoderAsync()
    {
        var loader = new TaskStreamLoader();
        using var host = WorkFixture.Create(_root.FullName, new ScriptedHandler(), loader: loader);
        var resources = host.Services.GetRequiredService<IWorkResources>();
        string path = Path.Combine(_root.FullName, "approved.txt");
        await File.WriteAllTextAsync(path, "old");
        var files = await resources.CaptureAsync([path], default);
        await File.WriteAllTextAsync(path, "new");
        await Assert.ThrowsAsync<InvalidDataException>(() => resources.LoadAsync(files, default));
        Assert.Equal(0, loader.Reads);
        await File.WriteAllTextAsync(path, "old");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => resources.LoadAsync(files, new(true)));
        Assert.Equal("old", Assert.Single(await resources.LoadAsync(files, default)).Content);
        Assert.Equal(1, loader.Reads);
    }

    [Fact]
    public async Task RequiredInputsAreCheckedBeforeDispatchAndSkillReadsAsync()
    {
        using var host = Build(new ScriptedHandler());
        var queue = host.Services.GetRequiredService<IWorkDispatcher>();
        Assert.Throws<ArgumentNullException>("target", () => queue.HasDue(default, null!));
        Assert.Throws<ArgumentNullException>("result", () => queue.Settle(null!));
        var task = new WorkItem { Name = "x", Goal = "Run", Model = "m", Provider = "local", Limits = new() };
        var work = new WorkExecution(host.Services.GetRequiredService<IWorkRepository>(), task, null);
        Assert.Throws<ArgumentNullException>("parent", () => new WorkExecution(null!, 1, 1));
        Assert.Throws<ArgumentNullException>("result", () => work.ToolFinished(null!));
        Assert.Throws<ArgumentNullException>("records", () => RequestedResult.CorrectComparison("q", "r", null!));
        var loader = host.Services.GetRequiredService<Skills.ISkillLoader>();
        using var client = new CodexProvider(Options.Create(new CodexOptions()));
        var error = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            loader.ResolveAsync("missing", null!, client, default));
        Assert.Equal("preview", error.ParamName);
        Assert.False(File.Exists(Path.Combine(_root.FullName, "tasks-v1.sqlite")));
    }

    [Fact]
    public void RequiredArgumentsFailBeforeRenderingOrOpeningStorage()
    {
        Assert.Throws<ArgumentNullException>("value", () => RequestedResult.RenderReport("Result:", null!, "a", "b"));
        Assert.Throws<ArgumentNullException>("first", () => RequestedResult.RenderReport("Result:", "1", null!, "b"));
        Assert.Throws<ArgumentNullException>("second", () => RequestedResult.RenderReport("Result:", "1", "a", null!));
        var task = new AgentTask("Read", false, null);
        Assert.Throws<ArgumentNullException>("name", () => task.OffersBuiltInTool(null!));
        string root = Path.Combine(_root.FullName, "unused");
        using var services = Storage(root);
        var repository = services.GetRequiredService<IWorkRepository>();
        var schedules = services.GetRequiredService<IWorkScheduler>();
        Assert.Throws<ArgumentNullException>("name", () => repository.Read(null!));
        Assert.Throws<ArgumentNullException>("name", () => schedules.Unschedule((string)null!));
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void StoredTaskAndScheduleCannotDropTheirVersion()
    {
        using var services = Storage(_root.FullName);
        var database = services.GetRequiredService<IWorkDatabase>();
        var repository = services.GetRequiredService<IWorkRepository>();
        var schedules = services.GetRequiredService<IWorkScheduler>();
        var item = repository.Create(new WorkItem
        {
            Name = "budget",
            Goal = "Read",
            Model = "m",
            Provider = "local",
            Limits = new(),
            State = WorkState.Paused,
            Steps = ["Read"],
            Policy = WorkExecutionPolicy.Capture(new RunOptions { MaxTokens = 7 })
        });
        schedules.Schedule(new WorkSchedule(item.Name, DateTimeOffset.UtcNow, "once", 1), item);
        Assert.Single(schedules.InspectSchedules().Items);
        database.Execute(command =>
        {
            command.CommandText = """
                UPDATE jobs SET body=json_remove(body,'$.SchemaVersion','$.Policy.MaxTokens');
                UPDATE schedules SET body=json_remove(body,'$.SchemaVersion');
                """;
            return command.ExecuteNonQuery();
        });
        Assert.Throws<InvalidDataException>(() => repository.Read(item.Name));
        Assert.Equal(item.Name, Assert.Single(repository.ReadAll().Unreadable));
        Assert.Equal(item.Name, Assert.Single(schedules.InspectSchedules().Unreadable));
    }

    [Fact]
    public void RestoreChecksTheRemainingGraphAndPreviouslyAnsweredQuestions()
    {
        var item = new WorkItem
        {
            Name = "history",
            Goal = "Test",
            Model = "m",
            Provider = "local",
            State = WorkState.Paused,
            Steps = ["read", "report"],
            Limits = new(),
            Replies = [new WorkReply(1, "Which year?", "2025")]
        };
        WorkItem Read(WorkItem snapshot) => WorkSnapshotCodec.Decode(JsonSerializer.Serialize(snapshot), item.Name);
        Assert.Equal("2025", Assert.Single(Read(item).Replies).Answer);
        Assert.Empty(Read(item with { Steps = [], Replies = [] }).Steps);
        foreach (string step in new[] { "[calc:invalid]", "[file:unknown] read", "+ pending" })
        {
            Assert.Throws<InvalidDataException>(() => Read(item with { Steps = [step, "report"], Parallel = true }));
        }
        foreach (var reply in new[] { new WorkReply(-1, "q", "a"), new WorkReply(2, "q", "a"),
            new WorkReply(1, "", "a"), new WorkReply(1, "q", null!) })
        {
            Assert.Throws<InvalidDataException>(() => Read(item with { Replies = [reply] }));
        }
    }

    [Fact]
    public void StoredFactsAndCalculationInputsMustMatchTheOriginalObservation()
    {
        var source = new WorkSource("S1.1", "calculator", "result", "12", "6+6");
        var fact = new WorkFact("F1.1", source.Id, "12");
        var entry = new WorkEvidence { Step = 1, Sources = [source], Facts = [fact] };
        var task = new WorkItem
        {
            Name = "calc",
            Goal = "Add",
            Model = "m",
            Provider = "local",
            Limits = new(),
            State = WorkState.Paused,
            Results = ["12"],
            Steps = ["compute", "report"],
            Evidence = [entry]
        };
        WorkItem Read(WorkEvidence evidence) => WorkSnapshotCodec.Decode(
            JsonSerializer.Serialize(task with { Evidence = [evidence] }), task.Name);
        Assert.Equal("12", Read(entry).Evidence[0].Facts[0].Quote);
        foreach (string value in new[] { "2", "999", "" })
        {
            Assert.Throws<InvalidDataException>(() => Read(entry with { Facts = [fact with { Quote = value }] }));
        }
        Assert.Throws<InvalidDataException>(() => Read(entry with { Operand = new WorkOperand("key", "F7.6") }));
        var formula = new WorkFormula(SimpleAgent.Models.Tools.ArithmeticOperation.Add, fact.Key, fact.Key);
        Assert.Throws<InvalidDataException>(() => Read(entry with { ExecutedFormula = formula }));
        Assert.Throws<InvalidDataException>(() => Read(entry with { Claims = [new WorkClaim("x", "42", source.Id)] }));
    }

    [Theory]
    [InlineData("AccountId")]
    [InlineData("ScheduledBy")]
    [InlineData("KnowledgeCount")]
    [InlineData("Files")]
    [InlineData("Notes")]
    [InlineData("Skill")]
    [InlineData("ConnectorId")]
    [InlineData("Web")]
    [InlineData("Route")]
    [InlineData("Attempt")]
    [InlineData("Updated")]
    [InlineData("State")]
    [InlineData("ReviewPlan")]
    [InlineData("RequiresTurnReview")]
    [InlineData("Validate")]
    [InlineData("Requests")]
    [InlineData("Tools")]
    [InlineData("Tokens")]
    [InlineData("MissingUsage")]
    [InlineData("Elapsed")]
    [InlineData("Revision")]
    [InlineData("Results")]
    public void CancelledTasksCannotLoseExecutionStateOnRestore(string field)
    {
        var item = new WorkItem
        {
            Name = "terminal",
            Goal = "Test",
            Model = "m",
            Provider = "local",
            State = WorkState.Cancelled,
            Steps = ["original"],
            Limits = new(),
            Policy = WorkExecutionPolicy.Capture(new RunOptions())
        };
        var body = JsonNode.Parse(WorkSnapshotCodec.Encode(item))!.AsObject();
        WorkItem Read() => WorkSnapshotCodec.Decode(body.ToJsonString(), item.Name);
        Assert.Equal(WorkState.Cancelled, Read().State);
        var unowned = item with { Provider = ProviderIdentity.CODEX, AccountId = " ", State = WorkState.Paused };
        Assert.False(unowned.CanSchedule);
        Assert.Throws<InvalidDataException>(() => WorkSnapshotCodec.Encode(unowned));
        Assert.Throws<InvalidDataException>(() => WorkSnapshotCodec.Encode(item with { ScheduledBy = " " }));
        Assert.True(body.Remove(field));
        Assert.Throws<InvalidDataException>(() => Read());
    }

    [Theory]
    [InlineData("Policy.Permissions", "MaxToolCalls")]
    [InlineData("Policy", "MaxTurns")]
    [InlineData("Policy", "MaxTokens")]
    [InlineData("Policy", "MaxExternalTools")]
    [InlineData("Limits", "MaxParallelism")]
    [InlineData("Limits", "MaxRequests")]
    [InlineData("Limits", "MaxTokens")]
    [InlineData("Limits", "MaxTools")]
    [InlineData("Limits", "MaxMinutes")]
    [InlineData("Limits", "DailyRequests")]
    [InlineData("Limits", "MonthlyRequests")]
    public void MissingCeilingsCannotIncreaseTheSavedAllowance(string section, string field)
    {
        var item = new WorkItem
        {
            Name = "budget",
            Goal = "Test",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions { MaxRequests = 2 },
            Policy = WorkExecutionPolicy.Capture(new RunOptions
            {
                MaxTokens = 7,
                AgentPolicies = new AgentPolicies { MaxToolCalls = 1 }
            })
        };
        var body = JsonNode.Parse(WorkSnapshotCodec.Encode(item))!.AsObject();
        WorkItem Read() => WorkSnapshotCodec.Decode(body.ToJsonString(), item.Name);
        Assert.Equal(7, Read().Budget.Tokens);
        Assert.Equal(1, Read().Budget.Tools);
        Assert.Equal(2, Read().Budget.Requests);
        var parent = section.Split('.').Aggregate((JsonNode)body, (current, key) => current[key]!);
        Assert.True(parent.AsObject().Remove(field));
        Assert.Throws<InvalidDataException>(() => Read());
        body.Remove("SchemaVersion");
        Assert.Equal(item.Name, Read().Name);
    }

    [Fact]
    public void EvidenceReferencesRespectTheCommittedPrefix()
    {
        var source = new WorkSource("S1.1", "calculator", "result", "2", "1+1");
        var fact = new WorkFact("F1.1", "S1.1", "2");
        var evidence = new WorkEvidence { Step = 1, Sources = [source], Facts = [fact] };
        var task = new WorkItem
        {
            Name = "proof",
            Goal = "Compute",
            Provider = "local",
            Model = "m",
            Limits = new(),
            State = WorkState.Paused,
            Steps = ["compute", "report"],
            Results = ["2"],
            Evidence = [evidence]
        };
        WorkInvariants.Validate(task);
        WorkInvariants.Validate(task with { Evidence = [] });
        void Reject(WorkItem invalid) => Assert.Throws<InvalidDataException>(() =>
            WorkSnapshotCodec.Decode(JsonSerializer.Serialize(invalid), invalid.Name));
        var next = new WorkEvidence
        {
            Step = 2,
            Sources = [new WorkSource("S2.1", "calculator", "result", "2", "1+1")]
        };
        var done = task with { State = WorkState.Completed, Results = ["2", "2"] };
        WorkInvariants.Validate(done with { Evidence = [next] });
        Reject(done with { Evidence = [next, evidence with { Claims = [new WorkClaim("2", "2", "S2.1")] }] });
        var plan = task with { Validate = true, Steps = ["Read source", "[calc:add F1.1 F1.1]", "Report"] };
        var calc = WorkFormula.Parse(plan, plan.Steps, 1)!.Evaluate(plan)!;
        var saved = WorkTransitions.Accept(plan, calc.Answer, calc.Evidence) with { State = WorkState.Paused };
        Assert.Equal("4", WorkSnapshotCodec.Decode(WorkSnapshotCodec.Encode(saved), saved.Name).Results[1]);
        Reject(saved with { Steps = ["Read source", "[calc:subtract F1.1 F1.1]", "Report"] });
        Reject(saved with { Results = ["2", "999"] });
        var current = saved with { Policy = WorkExecutionPolicy.Capture(new RunOptions()) };
        var body = JsonNode.Parse(WorkSnapshotCodec.Encode(current))!.AsObject();
        Assert.Equal("4", WorkSnapshotCodec.Decode(body.ToJsonString(), current.Name, 2).Results[1]);
        var findings = body["Evidence"]!.AsArray();
        findings[1]!.AsObject().Remove("ExecutedFormula");
        body["Results"]![1] = "999";
        Assert.Throws<InvalidDataException>(() => WorkSnapshotCodec.Decode(body.ToJsonString(), current.Name, 2));
        findings.RemoveAt(1);
        Assert.Throws<InvalidDataException>(() => WorkSnapshotCodec.Decode(body.ToJsonString(), current.Name, 2));
        Reject(saved with
        {
            Results = ["2", "999"],
            Evidence = [evidence, calc.Evidence with
            {
                Facts = [new WorkFact("F2.1", "S2.1", "999")],
                Claims = [new WorkClaim("999", "999", "S2.1")],
                Sources = [calc.Evidence.Sources[0] with { Excerpt = "999" }]
            }]
        });
        var bound = task with
        {
            Steps = ["[file:data.csv] Read", "Report"],
            Files = [new WorkFile("data.csv", new string('A', 64))]
        };
        WorkInvariants.Validate(bound);
        Reject(bound with { Files = [] });
        Reject(task with { Goal = new string('a', WorkItem.MAX_GOAL_LENGTH + 1) });
        Reject(task with { Files = [new WorkFile("x.csv", "a"), new WorkFile("dir/X.csv", "b")] });
        Reject(task with { Route = new WorkRoute((WorkStrategy)99, "bad") });
        Reject(task with { Route = new WorkRoute(WorkStrategy.Single, "bad"), Web = true, UseWorkflow = true });
        Reject(task with { Approval = new WorkApproval(Guid.Empty, "", "") });
        Reject(task with
        {
            State = WorkState.Running,
            Attempt = Guid.NewGuid(),
            Approval = new WorkApproval(Guid.NewGuid(), "tool", "{}") { Attempt = Guid.NewGuid() }
        });
        Reject(task with { Evidence = [evidence, evidence] });
        Reject(task with { Evidence = [new WorkEvidence { Step = 99 }] });
        Reject(task with { Evidence = [evidence with { Sources = [source, source] }] });
        Reject(task with { Evidence = [evidence with { Facts = [fact, fact] }] });
        Reject(task with { Evidence = [evidence with { Sources = [] }] });
        Reject(task with { Evidence = [evidence with { Claims = [new WorkClaim("2", "2", "S1.2")] }] });
        Reject(task with { PendingDraft = new WorkDraft("2", evidence, "stale") });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IncompleteRepliesRetainSearchChargesAfterReopeningAsync(bool cancel)
    {
        using var services = Storage(_root.FullName);
        var repository = services.GetRequiredService<IWorkRepository>();
        var item = repository.Create(new WorkItem
        {
            Name = "search",
            Goal = "Check",
            Model = "m",
            Provider = "local",
            State = WorkState.Running,
            Limits = new WorkOptions { MaxTools = 2 }
        });
        var work = new WorkExecution(repository, item, null);
        work.BeginRequest();
        const string payload = """
            {"type":"response.incomplete","response":{"id":"r","incomplete_details":{"reason":"limit"},
            "output":[{"type":"web_search_call","status":"completed"},{"type":"web_search_call","status":"failed"}],
            "usage":{"total_tokens":5}}}
            """;
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "data: " + payload.ReplaceLineEndings("") + "\n\n"));
        var reader = new ResponsesStreamReader(new DiagnosticEvents(), new ResponseParser(false));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadStreamAsync(stream, default));
        var receipt = Assert.IsType<FailedUsage>(error.Data[typeof(FailedUsage)]);
        if (cancel)
        {
            repository.Change(item.Name, current => current with { State = WorkState.Cancelled });
            Assert.Throws<OperationCanceledException>(() => work.ModelFailed(receipt));
        }
        else
        {
            work.ModelFailed(receipt);
        }
        work.ModelFailed(receipt);
        var saved = repository.Read(item.Name);
        Assert.Equal(5, saved.Tokens);
        Assert.Equal(2, saved.Tools);
        Assert.Equal(0, saved.Budget.Tools);
        Assert.Equal(1, Assert.Single(saved.Timeline).ToolErrors);
    }

    [Fact]
    public void ContradictoryUsageStopsRequestsAndCannotBeRestoredAsFree()
    {
        using var services = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var repository = services.GetRequiredService<IWorkRepository>();
        var item = repository.Create(new WorkItem
        {
            Name = "meter",
            Goal = "Check",
            Model = "m",
            Provider = "local",
            State = WorkState.Running,
            Limits = new WorkOptions { MaxTokens = 7 }
        });
        var work = new WorkExecution(repository, item, null);
        work.BeginRequest();
        Assert.Throws<InvalidDataException>(() => work.Record(0, 4, 3, 0, 0));
        Assert.Throws<InvalidOperationException>(() => work.BeginRequest());
        var saved = repository.Read(item.Name);
        Assert.True(saved.MissingUsage);
        var row = Assert.Single(saved.Timeline);
        Assert.Null(row.Total);
        Assert.Throws<InvalidDataException>(() => WorkInvariants.Validate(saved with
        {
            Timeline = [row with { Total = 0 }]
        }));
        Assert.True(new SimpleAgent.Models.Runs.TokenUsage(null, null, 7).CanCharge);
    }

    [Theory]
    [InlineData("WebSearch")]
    [InlineData("WebRead")]
    [InlineData("FileRead")]
    [InlineData("FileWrite")]
    [InlineData("ExternalMcp")]
    public void MissingPermissionsCannotBecomeImplicitGrants(string field)
    {
        var item = new WorkItem
        {
            Name = "policy",
            Goal = "Test",
            Model = "m",
            Provider = "responses",
            Limits = new(),
            Policy = WorkExecutionPolicy.Capture(new RunOptions
            {
                AgentPolicies = new AgentPolicies { ExternalMcp = ToolPermission.RequireApproval }
            })
        };
        var body = JsonNode.Parse(WorkSnapshotCodec.Encode(item))!.AsObject();
        WorkItem Read() => WorkSnapshotCodec.Decode(body.ToJsonString(), item.Name);
        Assert.Equal(ToolPermission.RequireApproval, Read().Policy!.Permissions.ExternalMcp);
        body["Policy"]!["Permissions"]!.AsObject().Remove(field);
        Assert.Throws<InvalidDataException>(() => Read());
        body.Remove("Policy");
        Assert.Throws<InvalidDataException>(() => Read());
        body.Remove("SchemaVersion");
        Assert.Null(Read().Policy);
    }

    [Theory]
    [InlineData(true, true, WorkState.NeedsReview, "Budget exhausted")]
    [InlineData(false, true, WorkState.Failed, "Time limit reached")]
    [InlineData(true, false, WorkState.Failed, "TimeoutException")]
    public void FailurePolicyPreservesPhaseAndCheckedTimeouts(bool validate, bool expired,
        WorkState expected, string message)
    {
        var item = new WorkItem
        {
            Name = "failed",
            Goal = "Compare",
            Model = "m",
            Provider = "local",
            State = WorkState.Planning,
            Validate = validate,
            Limits = new WorkOptions()
        };
        var failed = WorkFailurePolicy.Apply(item, new TimeoutException(), WorkFailure.STEP, 0, expired);
        Assert.Equal(expected, failed.State);
        Assert.Equal(message, failed.Error);
        Assert.Equal(expected == WorkState.Failed ? "planning" : "step", failed.Failure?.Phase);
        Assert.Equal(WorkState.Planning, item.State);
    }

    [Fact]
    public void StoreContractOnlyExposesUserActions()
    {
        Assert.Empty(typeof(IWorkStore).GetMethods(System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Instance));
        using var host = Build(new ScriptedHandler());
        var store = host.Services.GetRequiredService<IWorkStore>();
        Assert.DoesNotContain(store.GetType().GetInterfaces(), contract => !contract.IsPublic);
    }

    [Fact]
    public void LocalTaskRecallDoesNotSwitchTheInteractiveProfile()
    {
        using var host = Build(new ScriptedHandler());
        var interactive = host.Services.GetRequiredService<IMemoryWorkspace>();
        var recall = host.Services.GetRequiredService<ILocalRecall>();
        interactive.SelectProfile("team");
        interactive.Add("fact", "Shared note");
        interactive.SelectProfile("personal");
        interactive.Add("fact", "Private note");
        Assert.Equal("[fact] Shared note", Assert.Single(recall.Recall("team", "note")));
        Assert.Equal("personal", interactive.ActiveProfile);
        Assert.Throws<ArgumentException>(() => recall.Recall("../team", "note"));
    }

    [Fact]
    public void RawReadsLeaveInterruptedTasksUntouchedUntilRecovery()
    {
        using var host = Build(new ScriptedHandler());
        var repository = host.Services.GetRequiredService<IWorkRepository>();
        var store = host.Services.GetRequiredService<IWorkStore>();
        var item = repository.Create(new WorkItem
        {
            Name = "orphan",
            Goal = "Compare",
            Model = "m",
            Provider = "local",
            State = WorkState.Running,
            Limits = new WorkOptions()
        });
        Assert.Equal(WorkState.Running, Assert.Single(repository.ReadAll().Items).State);
        Assert.Equal(WorkState.Running, repository.Read(item.Name).State);
        using (host.Services.GetRequiredService<IWorkLease>().Acquire(item.Name))
        {
            Assert.Equal(WorkState.Running, store.Get(item.Name).State);
        }
        Assert.Equal(WorkState.Paused, store.Get(item.Name).State);
        Assert.Equal("Interrupted", repository.Read(item.Name).Error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ProgressFailuresCannotUndoCommittedStepsAsync(int count)
    {
        var handler = new ScriptedHandler(PLAN, Complete("one", Message("First")), Complete("two", Message("Done")));
        using var host = Build(handler);
        await host.StartAsync();
        var store = host.Services.GetRequiredService<IWorkStore>();
        var repository = host.Services.GetRequiredService<IWorkRepository>();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        bool failed = false;
        var item = await engine.StartAsync("notify", "Report", [], false, false, snapshot =>
        {
            if (snapshot.Results.Length == count)
            {
                failed = true;
                throw new IOException("Closed output");
            }
        }, default);
        Assert.True(failed);
        Assert.Equal(WorkState.Completed, item.State);
        Assert.Equal(WorkState.Completed, store.Get(item.Name).State);
        Assert.Equal(2, item.Results.Length);
        Assert.Equal(3, handler.Requests.Count);

        // A previous release could record Failed after the last result had already been committed.
        repository.Change(item.Name, saved => saved with { State = WorkState.Failed });
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ContinueAsync(item.Name, true, null, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ReplanAsync(item.Name, null, default));
        Assert.Throws<InvalidDataException>(() =>
            repository.Change(item.Name, saved => saved with { State = WorkState.Planning }));
        Assert.Throws<InvalidDataException>(() => repository.Change(item.Name, saved => saved with { Name = "other" }));
        Assert.Equal(WorkState.Failed, store.Get(item.Name).State);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(2, store.Get(item.Name).Results.Length);
        await host.StopAsync();
    }

    [Theory]
    [InlineData("once")]
    [InlineData("daily")]
    public async Task WorkflowWorkerSkipsAdaptivePlansBeforeReservationAsync(string frequency)
    {
        using var host = Build(new ScriptedHandler(PLAN, Complete("one", Message("Done"))));
        await host.StartAsync();
        var store = host.Services.GetRequiredService<IWorkStore>();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        await engine.CreateAsync("adaptive", "Compare", new WorkSetup { Adaptive = true, PlanOnly = true },
            null, default);
        await engine.StartAsync("manual", "Explain", [], false, true, null, default);
        var due = DateTimeOffset.UtcNow.AddMinutes(-1);
        store.Schedule(new WorkSchedule("adaptive", due, frequency, 9));
        store.Schedule(new WorkSchedule("manual", due, "once", 1));
        using var other = WorkFixture.Create(_root.FullName, new ScriptedHandler(),
            run: new RunOptions { UseWorkflow = true });
        await other.StartAsync();
        var dispatcher = other.Services.GetRequiredService<IWorkDispatcher>();
        var target = await other.Services.GetRequiredService<IWorkEngine>().ScheduleTargetAsync(due, default);
        Assert.NotNull(target);
        var manual = Assert.IsType<WorkItem>(dispatcher.Take(due, target));
        Assert.Equal("manual", manual.ScheduledBy);
        using var strict = ActivatorUtilities.CreateInstance<ScheduleWorker>(other.Services, TimeProvider.System);
        Assert.False(await strict.DispatchAsync(default));
        Assert.Equal(due, Assert.Single(store.Schedules()).Due);
        Assert.DoesNotContain(store.List(), item => item.ScheduledBy == "adaptive");
        using var compatible = ActivatorUtilities.CreateInstance<ScheduleWorker>(host.Services, TimeProvider.System);
        Assert.True(await compatible.DispatchAsync(default));
        Assert.False(await compatible.DispatchAsync(default));
        Assert.Equal(WorkState.Completed, Assert.Single(store.List(), x => x.ScheduledBy == "adaptive").State);
        Assert.Equal(frequency == "once" ? 0 : 1, store.Schedules().Count);
        await other.StopAsync();
        await host.StopAsync();
    }

    [Fact]
    public async Task CancellationKeepsReportedPlannerUsageButRejectsThePlanAsync()
    {
        IWorkStore? store = null;
        var handler = new ScriptedHandler
        {
            Respond = _ =>
            {
                store!.Cancel("cancel");
                return PLAN;
            }
        };
        using var host = Build(handler);
        await host.StartAsync();
        store = host.Services.GetRequiredService<IWorkStore>();
        var result = await host.Services.GetRequiredService<IWorkEngine>()
            .StartAsync("cancel", "Stop during planning", [], false, true, null, default);
        Assert.Equal(WorkState.Cancelled, result.State);
        var saved = store.Get(result.Name);
        Assert.Equal(7, saved.Tokens);
        Assert.Equal(7, Assert.Single(saved.Timeline).Total);
        Assert.False(saved.MissingUsage);
        Assert.Empty(saved.Steps);
        Assert.Single(handler.Requests);
        await host.StopAsync();
    }

    [Theory]
    [InlineData(9L)]
    [InlineData(null)]
    public void CancelledBranchesSettleOnceWithoutPublishingResults(long? tokens)
    {
        using var storeServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(new WorkOptions { Root = _root.FullName }))).BuildServiceProvider();
        var store = storeServices.GetRequiredService<IWorkStore>();
        var repository = storeServices.GetRequiredService<IWorkRepository>();
        var leases = storeServices.GetRequiredService<IWorkLease>();
        using var lease = leases.Acquire("stop");
        var item = repository.Create(new WorkItem
        {
            Name = "stop",
            Goal = "Compare",
            Model = "m",
            Provider = "local",
            State = WorkState.Running,
            Limits = new WorkOptions()
        });
        var parent = new WorkExecution(repository, item, null);
        var left = new WorkExecution(parent, 1, 1);
        var right = new WorkExecution(parent, 2, 1);
        left.BeginRequest();
        right.BeginRequest();
        store.Cancel(item.Name);
        Assert.Throws<OperationCanceledException>(() => right.Record(tokens, 1, null, 1, 0));
        Assert.Throws<OperationCanceledException>(() => left.Record(7, 5, 2, 0, 0));
        left.Record(7, 5, 2, 0, 0);
        Assert.Throws<OperationCanceledException>(() => parent.BeginRequest());
        var saved = store.Get(item.Name);
        Assert.Equal(WorkState.Cancelled, saved.State);
        Assert.Equal(2, saved.Requests);
        Assert.Equal(7 + (tokens ?? 0), saved.Tokens);
        Assert.Equal(1, saved.Tools);
        Assert.Equal(!tokens.HasValue, saved.MissingUsage);
        Assert.All(saved.Timeline, row => Assert.NotNull(row.Duration));
        Assert.Empty(saved.Results);
    }

    [Fact]
    public async Task UnreadableRowsDoNotHideOtherTasksOrAllowExecutionAsync()
    {
        var handler = new ScriptedHandler(PLAN);
        using var host = Build(handler);
        await host.StartAsync();
        var store = host.Services.GetRequiredService<IWorkStore>();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        await engine.StartAsync("valid", "Report", [], false, true, null, default);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_root.FullName, "tasks-v1.sqlite"),
            Pooling = false
        }.ConnectionString);
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = """
            INSERT INTO jobs(name,body,updated) VALUES('broken','{',0);
            INSERT INTO jobs(name,body,updated)
            SELECT 'swapped', json_set(body,'$.Name','swapped','$.Evidence',
              json('[{"Step":1,"Facts":[{"Id":"S1.1","SourceId":"F1.1","Quote":"text"}]}]')),1
            FROM jobs WHERE name = 'valid';
            """;
        query.ExecuteNonQuery();
        var listing = store.Inspect();
        Assert.Equal("valid", Assert.Single(listing.Items).Name);
        Assert.Equal("valid", Assert.Single(store.List()).Name);
        Assert.Equal<string>(["swapped", "broken"], listing.Unreadable);
        foreach (var name in listing.Unreadable)
        {
            Assert.Throws<InvalidDataException>(() => store.Get(name));
            await Assert.ThrowsAsync<InvalidDataException>(() => engine.ContinueAsync(name, false, null, default));
        }
        Assert.Single(handler.Requests);
        query.CommandText = "SELECT body FROM jobs WHERE name = 'broken'";
        Assert.Equal("{", query.ExecuteScalar());
        await host.StopAsync();
    }

    [Theory]
    [InlineData("$.Steps", "[null, \"Report\"]")]
    [InlineData("$.Steps", "[\"   \"]")]
    [InlineData("$.Results", "[\"a\",\"b\"]")]
    [InlineData("$.Results", "[null]")]
    [InlineData("$.Tokens", "-1")]
    [InlineData("$.Repairs", "-1")]
    [InlineData("$.Replans", "-1")]
    [InlineData("$.Rejections", "-1")]
    [InlineData("$.Requests", "0")]
    [InlineData("$.Tokens", "0")]
    [InlineData("$.Timeline[0].Number", "2")]
    [InlineData("$.Timeline[0].Tools", "1")]
    [InlineData("$.Timeline[0].Total", "null")]
    [InlineData("$.Timeline", "[null]")]
    [InlineData("$.Limits.MaxRequests", "0")]
    [InlineData("$.Buffered", "[{}]")]
    [InlineData("$.Policy.Permissions", "null")]
    [InlineData("$.Policy.Permissions.WebSearch", "99")]
    [InlineData("$.Policy.Permissions.WebRead", "99")]
    [InlineData("$.Policy.Permissions.FileRead", "99")]
    [InlineData("$.Policy.Permissions.FileWrite", "99")]
    [InlineData("$.Policy.Permissions.ExternalMcp", "99")]
    public async Task InconsistentSnapshotsAreRejectedBeforeExecutionAsync(string path, string value)
    {
        var handler = new ScriptedHandler(PLAN);
        using var host = Build(handler);
        await host.StartAsync();
        var store = host.Services.GetRequiredService<IWorkStore>();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        await engine.StartAsync("orphan", "Research", [], false, true, null, default);
        using var db = new SqliteConnection($"Data Source={_root.FullName}/tasks-v1.sqlite;Pooling=False");
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = "UPDATE jobs SET body=json_set(body,$path,json($value)) WHERE name='orphan'";
        query.Parameters.AddWithValue("$path", path);
        query.Parameters.AddWithValue("$value", value);
        Assert.Equal(1, query.ExecuteNonQuery());
        query.CommandText = "SELECT body FROM jobs WHERE name='orphan'";
        var original = query.ExecuteScalar();
        Assert.Equal("orphan", Assert.Single(store.Inspect().Unreadable));
        await Assert.ThrowsAsync<InvalidDataException>(() => engine.ContinueAsync("orphan", false, null, default));
        Assert.Equal(original, query.ExecuteScalar());
        Assert.Single(handler.Requests);
        await host.StopAsync();
    }

    [Fact]
    public async Task OfflinePlanDescribesLocalToolsWithoutCallingThemAsync()
    {
        var scripted = new ScriptedHandler(PLAN);
        using var host = Build(scripted);
        await host.StartAsync();
        var result = await host.Services.GetRequiredService<IWorkEngine>()
            .StartAsync("temperature", "Convert temperature", [], false, true, null, default);
        Assert.Equal(WorkState.Paused, result.State);
        Assert.Equal(0, result.Tools);
        var request = Assert.Single(scripted.Requests);
        var input = request.GetProperty("input").ToString();
        Assert.Contains("unit_convert", input);
        Assert.Contains("date_math", input);
        Assert.Contains("calculator", input);
        Assert.False(request.TryGetProperty("tools", out var tools) && tools.GetArrayLength() > 0);
        await host.StopAsync();
    }

    [Theory]
    [InlineData("6", "S1.1")]
    [InlineData("7", null)]
    public async Task MatchesObservedCalculationsAndCarriesEvidenceAsync(string quote, string? expected)
    {
        var scripted = new ScriptedHandler(PLAN, Calculate(), Finding("first", "calculator", quote),
            Finding("last", "S1.1", "6"));
        using var host = Build(scripted);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        await engine.StartAsync("guide", "Compute", [], false, false, null, default);
        var item = host.Services.GetRequiredService<IWorkStore>().Get("guide");
        Assert.Equal("Total 6", item.Results[0]);
        Assert.Equal(expected, Assert.Single(item.Evidence[0].Claims).SourceId);
        Assert.EndsWith(" = 6", Assert.Single(item.Evidence[0].Sources).Detail);
        Assert.Equal("S1.1", Assert.Single(item.Evidence[1].Claims).SourceId);
        Assert.Contains("S1.1", scripted.Requests[^1].ToString());
        Assert.DoesNotContain("S1.1", WorkCommand.Statistics(item));
        await host.StopAsync();
    }
}
