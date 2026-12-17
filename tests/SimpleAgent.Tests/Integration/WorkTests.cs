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
public sealed class WorkTests : IDisposable
{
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
        var source = Assert.IsAssignableFrom<IWorkDispatchSource>(host.Services.GetRequiredService<IWorkStore>());
        Assert.Same(host.Services.GetRequiredService<IWorkDispatcher>(), source.Dispatcher);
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

    [Fact]
    public async Task ValidatedTaskRepairsOnceAndUsesPreviousEvidenceAsync()
    {
        var scripted = new ScriptedHandler(PLAN, Complete("bad", Message("unsupported")), Calculate(),
            Finding("fixed", "calculator", "6"), Finding("final", "S1.1", "6"));
        using var host = Build(scripted);
        await host.StartAsync();
        var result = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("checked", "Compute", [], false, false, null, default);
        Assert.Equal(WorkState.Completed, result.State);
        Assert.Equal(1, result.Rejections);
        Assert.Equal(1, result.Repairs);
        Assert.Equal(5, result.Requests);
        Assert.Equal(2, result.Results.Length);
        Assert.Null(result.PendingDraft);
        await host.StopAsync();
    }

    [Theory]
    [InlineData(3, 0)]
    [InlineData(4, 1)]
    public async Task BlocksWrongCalculationAndStopsWithinBudgetAsync(int requests, int repairs)
    {
        var scripted = new ScriptedHandler(PLAN, Calculate(), Finding("wrong", "calculator", "6", "Total 16"),
            Complete("again", Message("No sources")));
        using var host = Build(scripted, requests);
        await host.StartAsync();
        var item = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("checked", "Compute", [], false, false, null, default);
        Assert.Equal(WorkState.NeedsReview, item.State);
        Assert.Equal(requests, item.Requests);
        Assert.Equal(repairs, item.Repairs);
        Assert.Empty(item.Results);
        Assert.NotNull(item.PendingDraft);
        Assert.Throws<InvalidOperationException>(() => item.Export(Path.Combine(_root.FullName, "draft.md")));
        await host.StopAsync();
    }

    [Fact]
    public async Task ConflictReplansPendingStepsAndStopsForReviewAsync()
    {
        var conflict = Complete("conflict", Message("""
            {"answer":"Two totals","claims":[],"questions":[],"conflicts":["A vs B"],"assumptions":[]}
            """));
        var scripted = new ScriptedHandler(PLAN, conflict, PLAN.Replace("Compute", "Compare"));
        using var host = Build(scripted);
        await host.StartAsync();
        var item = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("checked", "Compute", [], false, false, null, default);
        Assert.Equal(WorkState.NeedsReview, item.State);
        Assert.Equal("Compare", item.Steps[0]);
        Assert.Contains("A vs B", scripted.Requests[^1].ToString());
        Assert.Equal(1, item.Replans);
        Assert.Empty(item.Results);
        await host.StopAsync();
    }

    [Fact]
    public async Task PersistsClarificationAndResumesOnlyAfterExplicitAnswerAsync()
    {
        var question = Complete("ask", Message("""
            {"answer":"Clarify","claims":[],"questions":["Which period?"],"assumptions":[],"conflicts":[]}
            """));
        var scripted = new ScriptedHandler(PLAN, question);
        using var host = Build(scripted);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var waiting = await engine.StartAsync("guide", "Compute", [], false, false, null, default);
        Assert.Equal(WorkState.WaitingForInput, waiting.State);
        Assert.Empty(waiting.Results);
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ContinueAsync("guide", false, null, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ReplanAsync("guide", null, default));
        await host.StopAsync();
        var next = new ScriptedHandler(Complete("a", Message("42")), Complete("b", Message("Done")));
        using var other = Build(next);
        await other.StartAsync();
        var store = other.Services.GetRequiredService<IWorkStore>();
        Assert.Equal("Which period?", store.Get("guide").Question);
        Assert.Throws<ArgumentException>(() => store.Answer(waiting, " "));
        Assert.Throws<InvalidOperationException>(() => store.Answer(waiting with { Requests = 0 }, "stale"));
        var saved = store.Answer(waiting, "December");
        Assert.Equal(WorkState.Paused, saved.State);
        Assert.Empty(next.Requests);
        Assert.Throws<InvalidOperationException>(() => store.Answer(waiting, "later"));
        var result = await other.Services.GetRequiredService<IWorkEngine>()
            .ContinueAsync("guide", false, null, default);
        Assert.Equal(WorkState.Completed, result.State);
        Assert.Equal(4, result.Requests);
        Assert.Contains("December", next.Requests[0].ToString());
        Assert.DoesNotContain("December", WorkCommand.Statistics(result));
        await other.StopAsync();
    }

    [Theory]
    [InlineData("Sent 71 crates", "Crates = 17", false)]
    [InlineData("Sent 17 crates", "Crates = 17", true)]
    [InlineData("Mass 17 kg", "Mass 17 mg", false)]
    [InlineData("Rate 10%", "Rate 10", false)]
    [InlineData("Mass 1,5 kg", "Mass 1.5 kg", true)]
    [InlineData("Mass 1 kg", "Mass 11 kg", false)]
    public void ChecksNumbersAndUnitsInsideClaims(string text, string quote, bool valid)
    {
        var source = new WorkSource("S1.1", "read_file", "a.txt", quote, "");
        Assert.Equal(valid, WorkQuantities.Supported(new WorkClaim(text, quote, source.Id), source));
    }

    [Fact]
    public void RejectsACopiedAmountWhenTheGoalRequiresCalculation()
    {
        var item = new WorkItem
        {
            Name = "verify",
            Goal = "Use the calculator",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Validate = true,
            Steps = ["Report"]
        };
        var evidence = new WorkEvidence
        {
            Step = 1,
            Structured = true,
            Fulfilled = true,
            Sources = [new("S1.1", "read_file", "total.txt", "137", "", true)],
            Claims = [new WorkClaim("137", "137", "S1.1")]
        };
        var draft = new WorkDraft("Result: 137", evidence, string.Empty);
        Assert.Contains("calculator", WorkValidation.Check(item, draft));
    }

    [Fact]
    public void ChecksInteriorQuantitiesOnFlattenedPdfPages()
    {
        const string page = "Page 2/2 · offset=0 · end of page\nHarbour access - night crew Current - signed " +
            "W2 | day | authorized | Pier 8 W3 | night | authorized | Pier 6 W4 | night | suspended | Pier 8";
        const string row = "W3 | night | authorized | Pier 6";
        var source = new WorkSource("S1.1", "pdf_read_page", "west.pdf", page, "");
        Assert.True(WorkQuantities.Supported(new WorkClaim(row, row, source.Id), source));
        Assert.False(WorkQuantities.Supported(new WorkClaim("Pier 8", row, source.Id), source));
        Assert.False(WorkQuantities.Covered(page, [new WorkClaim("2", "2", source.Id),
            new WorkClaim("0", "0", source.Id), new WorkClaim("8", "8", source.Id)]));
    }

    [Fact]
    public void ChecksUnreportedNumbersAndPartialMatches()
    {
        var claim = new WorkClaim("17", "17", "S1.1");
        Assert.False(WorkQuantities.Covered("117", [claim]));
        Assert.False(WorkQuantities.Covered("17 kg", [claim]));
        Assert.False(WorkQuantities.Covered("17 crates and 9 boxes", [claim]));
        Assert.True(WorkQuantities.Covered("17 crates", [claim]));
    }

    [Theory]
    [InlineData("[file:east.txt] Read the record")]
    [InlineData("Read EAST.txt.")]
    public async Task StartsEachLookupOnItsAssignedFileAfterResumeAsync(string step)
    {
        string[] paths = ["west.txt", "east.txt"];
        paths = paths.Select(name => Path.Combine(_root.FullName, name)).ToArray();
        foreach (var path in paths)
        {
            await File.WriteAllTextAsync(path, Path.GetFileName(path));
        }
        var handler = new ScriptedHandler(PLAN, Complete("one", Call("read", "read_file", "{}")),
            Complete("next", Message("East")), Complete("last", Message("Done")));
        using var host = Build(handler);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var store = host.Services.GetRequiredService<IWorkStore>();
        await engine.StartAsync("lookup", "Read both", paths, false, true, null, default);
        Assert.Throws<InvalidDataException>(() => store.Edit("lookup", ["[file:../other.txt] Read"]));
        Assert.Throws<InvalidDataException>(() => store.Edit("lookup", ["[file:east.txt] "]));
        store.Edit("lookup", [step, "Summarize"]);
        var result = await engine.ContinueAsync("lookup", false, null, default);
        var read = Assert.Single(result.Evidence[0].Sources);
        Assert.Equal("east.txt", read.Origin);
        Assert.True(read.Covers("east.txt"));
        Assert.False(read.Covers("west.txt"));
        Assert.Contains("east.txt", read.Excerpt);
        Assert.DoesNotContain("west.txt", read.Excerpt);
        await host.StopAsync();
    }

    [Theory]
    [InlineData("both", "[file:east.txt] Read", "Missing evidence from east.txt")]
    [InlineData("Compare west.txt and east.txt", "Read", "Missing evidence from east.txt")]
    [InlineData("Compare west.txt and northeast.txt", "Read", "accept")]
    public void RequiresDistinctCitedInputsEvenWhenBothWereRead(string goal, string lookup, string expected)
    {
        var item = new WorkItem
        {
            Name = "verify",
            Goal = goal,
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Files = [new("west.txt", "w"), new("east.txt", "e")],
            Steps = [lookup, "Compare"],
            Results = ["Lookup"],
            Evidence = [new WorkEvidence
            {
                Step = 1, Sources = [new("S1.1", "read_file", "west.txt", "West", "", true),
                    new("S1.2", "read_file", "east.txt", "East", "", true)]
            }]
        };
        var first = new WorkClaim("West", "West", "S1.1");
        var second = new WorkClaim("East", "East", "S1.2");
        var draft = new WorkDraft("West West", new WorkEvidence
        {
            Step = 2,
            Structured = true,
            Fulfilled = true,
            Claims = [first, first]
        }, "");
        Assert.Equal(expected, WorkValidation.Check(item, draft));
        var fixedDraft = draft with
        {
            Answer = "West East",
            Evidence = draft.Evidence with { Claims = [first, second] }
        };
        Assert.Equal("accept", WorkValidation.Check(item, fixedDraft));
    }

    [Theory]
    [InlineData(true, false, WorkState.Completed, 5)]
    [InlineData(true, true, WorkState.WaitingForInput, 3)]
    [InlineData(false, false, WorkState.WaitingForInput, 2)]
    public async Task RecoversOneBoundLookupWithoutAnsweringUserDecisionsAsync(bool lookup, bool repeat,
        WorkState expected, int calls)
    {
        string path = Path.Combine(_root.FullName, "east.txt");
        await File.WriteAllTextAsync(path, "Lilac");
        string question = Complete("ask", Message(JsonSerializer.Serialize(new
        {
            answer = "Lookup pending",
            claims = Array.Empty<string>(),
            needsLookup = lookup,
            questions = new[] { lookup ? "Where is the file?" : "Which period?" },
            assumptions = Array.Empty<string>(),
            conflicts = Array.Empty<string>()
        })));
        string step = Complete("record", Message("""
            {"answer":"Lilac","stepComplete":true,"fulfilled":false,
             "claims":[{"claim":"Lilac","source":"read_file","quote":"Lilac"}],
             "conflicts":[],"questions":[],"assumptions":[]}
            """));
        var handler = new ScriptedHandler(PLAN.Replace("Compute", "[file:east.txt] Read"), question,
            repeat ? question : Complete("lookup", Call("read", "read_file", "{}")),
            step, Finding("final", "S1.1", "Lilac", "Lilac"));
        using var host = Build(handler);
        await host.StartAsync();
        var result = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("decision", "Summarize", [path], false, false, null, default);
        Assert.Equal(expected, result.State);
        Assert.Equal(calls, result.Requests);
        Assert.Equal(lookup ? 1 : 0, result.Repairs);
        Assert.Empty(result.Replies);
        if (expected == WorkState.Completed)
        {
            Assert.True(result.Evidence[0].Fulfilled);
            Assert.Equal("Lilac", result.Results[^1]);
        }
        else
        {
            Assert.NotNull(result.Question);
            Assert.Empty(result.Results);
        }
        await host.StopAsync();
    }

    [Theory]
    [InlineData("Result: 646\nSky | billable cartons | 38\nCove | current fee per carton | 17")]
    [InlineData("Result: Raven\nmain | Raven | cleared\nmain | Raven | cleared")]
    public async Task RepairsEarlySynthesisWithAnIsolatedFactRequestAsync(string early)
    {
        const string row = "Cove | current fee per carton | 17";
        string path = Path.Combine(_root.FullName, "east.txt");
        await File.WriteAllTextAsync(path, row);
        var handler = new ScriptedHandler(PLAN.Replace("Compute", "[file:east.txt] Extract current fee"),
            Complete("read", Call("a", "read_file", "{}")), Complete("early", Message(early)),
            Complete("again", Call("b", "read_file", "{}")),
            Complete("facts", Message(JsonSerializer.Serialize(new
            {
                facts = new[] { row },
                question = "",
                conflict = "",
                needsLookup = false
            }))), Finding("last", "S1.1", row, row));
        using var host = Build(handler);
        await host.StartAsync();
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("isolated", "private-goal", [path], false, false, null, default);
        Assert.Equal(WorkState.Completed, job.State);
        Assert.Equal(1, job.Repairs);
        Assert.Equal(row, job.Results[0]);
        Assert.Equal(6, handler.Requests.Count);
        foreach (var request in handler.Requests.Skip(1).Take(4))
        {
            var format = request.GetProperty("text").GetProperty("format");
            Assert.True(format.GetProperty("strict").GetBoolean());
            Assert.Equal("document_facts", format.GetProperty("name").GetString());
            Assert.DoesNotContain("private-goal", request.ToString());
            Assert.DoesNotContain("Result:", request.ToString());
            Assert.DoesNotContain(request.GetProperty("tools").EnumerateArray(),
                tool => tool.GetProperty("name").GetString() is "calculator" or "web_search");
        }
        Assert.Contains("private-goal", handler.Requests[^1].ToString());
        Assert.False(handler.Requests[^1].TryGetProperty("text", out _));
        await host.StopAsync();
    }

    [Fact]
    public void SeparatesQuestionsFromCommittedDocumentFacts()
    {
        const string question = """{"facts":[],"question":"Which month?","conflict":"","needsLookup":false}""";
        var evidence = new WorkEvidence { Step = 1, Sources = [new("S1.1", "read_file", "a", "row", "", true)] };
        Assert.Empty(WorkFactCodec.Extract(question, evidence, "a", out var blocked));
        Assert.Equal("Which month?", Assert.Single(blocked!.Questions));
        Assert.Empty(WorkFactCodec.Extract(question.Replace("[]", "[\"row\"]"), evidence, "a", out blocked));
        Assert.Null(blocked);
    }

    [Theory]
    [InlineData("Beech | confirmed | Quarry", true)]
    [InlineData("Beech | proposed | Quarry", false)]
    public async Task BuildsIntermediateResultsFromExactBoundPassagesAsync(string quote, bool exact)
    {
        string path = Path.Combine(_root.FullName, "west.txt");
        const string row = "Beech | confirmed | Quarry";
        await File.WriteAllTextAsync(path, row);
        var handler = new ScriptedHandler(PLAN.Replace("Compute", "[file:west.txt] Read"),
            Complete("read", Call("read", "read_file", "{}")),
            Complete("extract", Message(JsonSerializer.Serialize(new { facts = new[] { quote } }))),
            Finding("last", "S1.1", row, "Quarry"));
        using var host = Build(handler, 4);
        await host.StartAsync();
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("extract", "Quote west.txt", [path], false, false, null, default);
        if (exact)
        {
            Assert.Equal(WorkState.Completed, job.State);
            Assert.Equal(row, job.Results[0]);
            Assert.Equal(new WorkFact("F1.1", "S1.1", row), Assert.Single(job.Evidence[0].Facts));
            Assert.Contains("F1.1", handler.Requests[^1].ToString());
        }
        else
        {
            Assert.Equal(WorkState.NeedsReview, job.State);
            Assert.Empty(job.Results);
        }
        await host.StopAsync();
    }

    [Theory]
    [InlineData("add", "47", "68", "115")]
    [InlineData("subtract", "203", "127", "76")]
    [InlineData("multiply", "-2", "2.5", "-5.0")]
    [InlineData("divide", "3", "2", "1.5")]
    [InlineData("divide", "3", "0", null)]
    [InlineData("add", "3 kg", "1", null)]
    [InlineData("subtract", "x", "1", null)]
    [InlineData("add", "2 and 3", "1", null)]
    public void ComputesOnlyExplicitDecimalFacts(string operation, string left, string right, string? expected)
    {
        var item = new WorkItem
        {
            Name = "calc",
            Model = "m",
            Provider = "local",
            Goal = "Run",
            Limits = new WorkOptions(),
            Validate = true,
            Steps = ["Read", "Read", $"[calc:{operation} F1.1 F2.1]", "Report"],
            Results = [left, right],
            Evidence = [new WorkEvidence { Facts = [new("F1.1", "S1.1", "left | " + left)] },
                new WorkEvidence { Facts = [new("F2.1", "S2.1", right)] }]
        };
        var formula = WorkFormula.Parse(item, item.Steps, 2)!;
        var draft = formula.Evaluate(item);
        Assert.Equal(expected, draft?.Answer);
        if (draft is not null)
        {
            Assert.Equal("accept", WorkValidation.Check(item, draft));
            Assert.Equal("F3.1", Assert.Single(draft.Evidence.Facts).Id);
        }
        Assert.Throws<InvalidDataException>(() => WorkFormula.Parse(item, ["[calc:add F1.1 F2.1]", "End"], 0));
        Assert.Throws<InvalidDataException>(() => WorkFormula.Parse(item, ["Read", "[calc:add F1.1 F1.1]"], 1));
    }

    [Theory]
    [InlineData("Count ACTIVE teams", "Blue | active teams | 9", true)]
    [InlineData("Count active teams", "Red | inactive teams | 5", false)]
    [InlineData("Count inactive teams", "Red | inactive teams | 5", true)]
    [InlineData("Count active teams", "9", false)]
    [InlineData("Compare totals", "Red | inactive teams | 5", true)]
    [InlineData("Use price (EUR)", "Other | price (USD) | 3", false)]
    public void MatchesCompleteLabelsAndVerbatimRowsBeforeArithmetic(string goal, string quote, bool expected)
    {
        const string data = "Red | inactive teams | 5\nBlue | active teams | 9\nPrice | price (EUR) | 4\n"
            + "Other | price (USD) | 3";
        var item = new WorkItem
        {
            Name = "verify",
            Goal = goal,
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Validate = true,
            Steps = ["Read", "[calc:add F1.1 F1.1]", "Report"],
            Results = [quote],
            Evidence = [new WorkEvidence
            {
                Step = 1, Sources = [new("S1.1", "read_file", "data.txt", data, "", true)],
                Facts = [new("F1.1", "S1.1", quote)]
            }]
        };
        Assert.Equal(expected, WorkFormula.Parse(item, item.Steps, 1)!.MatchesMeasures(item));
    }

    [Fact]
    public void FollowsChainedCalculationsToTheOriginalCitedRows()
    {
        const string units = "Delivered | 27";
        const string price = "Price | 14";
        const string other = "Returned | 4";
        var item = new WorkItem
        {
            Name = "chain",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Validate = true,
            Steps = ["Read", "[calc:multiply F1.1 F1.2]", "[calc:add F2.1 F1.2]", "Answer"],
            Results = ["Rows"],
            Evidence =
            [
                new WorkEvidence
                {
                    Step = 1, Sources = [new("S1.1", "read_file", "data.txt", $"{units}\n{price}\n{other}", "", true)],
                    Facts = [new("F1.1", "S1.1", units), new("F1.2", "S1.1", price), new("F1.3", "S1.1", other)]
                }
            ]
        };
        foreach (int index in new[] { 1, 2 })
        {
            var step = WorkFormula.Parse(item, item.Steps, index)!.Evaluate(item)!;
            item = item with { Results = item.Results.Add(step.Answer), Evidence = item.Evidence.Add(step.Evidence) };
        }
        var result = new WorkClaim("392", "392", "S3.1");
        var unitPrice = new WorkClaim(price, price, "S1.1");
        Assert.True(WorkFormula.InputsCited(item, [result, unitPrice, new(units, units, "S1.1")]));
        Assert.False(WorkFormula.InputsCited(item, [result, unitPrice, new(other, other, "S1.1")]));
        Assert.False(WorkFormula.InputsCited(item, [result, unitPrice, new(other, units, "S1.1")]));
    }

    [Fact]
    public async Task ComputesSavedFactsWithoutAModelRequestAsync()
    {
        var path = Path.Combine(_root.FullName, "input.txt");
        await File.WriteAllTextAsync(path, "West | 47\nEast | 68");
        var handler = new ScriptedHandler(PLAN, Complete("read", Call("a", "read_file", "{}")),
            Complete("facts", Message("""{"facts":["West | 47","East | 68"]}""")),
            Complete("end", Message("""
                {"answer":"115\nWest | 47\nEast | 68","fulfilled":true,"claims":[
                {"claim":"115","quote":"115","source":"S2.1"},
                {"claim":"West | 47","quote":"West | 47","source":"S1.1"},
                {"claim":"East | 68","quote":"East | 68","source":"S1.1"}],
                "conflicts":[],"questions":[],"assumptions":[]}
                """)));
        using var host = Build(handler, 4);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        await engine.StartValidatedAsync("sum", "Add", [path], false, true, null, default);
        var store = host.Services.GetRequiredService<IWorkStore>();
        store.Edit("sum", ["[file:input.txt] Read", "[calc:add F1.1 F1.2]", "Report"]);
        var job = await engine.ContinueAsync("sum", false, null, default);
        Assert.Equal(WorkState.Completed, job.State);
        Assert.Equal("115", job.Results[1]);
        Assert.Equal("47 + 68 = 115", Assert.Single(job.Evidence[1].Sources).Detail);
        Assert.Equal(4, job.Requests);
        Assert.Equal(2, job.Tools);
        Assert.DoesNotContain(job.Timeline, row => row.Step == 2 && !row.Planning);
        await host.StopAsync();
    }

    [Theory]
    [InlineData("Result: yes", "F2.1", true)]
    [InlineData("Result: yes", "F1.1", false)]
    [InlineData("Result: yes", "F3.1", false)]
    [InlineData("Result: 100", "F2.1", false)]
    [InlineData("Result: yes\nExtra", "F2.1", false)]
    public void RequiresSeparateObservationsForOneDecision(string decision, string east, bool valid)
    {
        const string inspection = "Orchid | inspection | pass";
        const string customs = "Copper | customs | clear";
        var item = new WorkItem
        {
            Name = "release",
            Goal = "Use west.txt and east.txt",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Files = [new("west.txt", "w"), new("east.txt", "e")],
            Validate = true,
            Steps = ["Read west", "Read east", "Decide"],
            Results = [inspection, customs],
            Evidence =
            [
                new WorkEvidence
                {
                    Step = 1, Sources = [new("S1.1", "read_file", "west.txt", inspection, "", true)],
                    Facts = [new("F1.1", "S1.1", inspection)]
                },
                new WorkEvidence
                {
                    Step = 2, Sources = [new("S2.1", "read_file", "east.txt", customs, "", true)],
                    Facts = [new("F2.1", "S2.1", customs)]
                }
            ]
        };
        var json = JsonSerializer.Serialize(new { decision, support = new[] { "F1.1", east }, fulfilled = true });
        var draft = WorkTemplate.Render(item, json, new WorkEvidence { Step = 3 });
        Assert.Equal(valid, draft is not null);
        if (draft is not null)
        {
            Assert.Equal("accept", WorkValidation.Check(item, draft));
            Assert.Equal(["S1.1", "S2.1"],
                draft.Evidence.Claims.Where(c => c.Claim == decision).Select(c => c.SourceId));
            Assert.Equal($"Result: yes\n{inspection}\n{customs}", draft.Answer.ReplaceLineEndings("\n"));
        }
    }

    [Theory]
    [InlineData("Site\tName\tTier", "\tJune\t", "June", true)]
    [InlineData("Name\tTier", "\tJune\tA", "June", false)]
    [InlineData("Name | City", "June | Pine", "June", true)]
    [InlineData("City | Supplier name", "Cedar | June", "June", true)]
    [InlineData("City\tName\tTier", "Cedar\tJUNE\tA", "June", true)]
    [InlineData("Имя участника | Город", "June | Pine", "June", true)]
    [InlineData("City | Name", "Pine | June", "Pine", false)]
    [InlineData("Name | City", "Junebug | Pine", "June", false)]
    [InlineData("Name | City", "June | Pine | Extra", "June", false)]
    [InlineData("Name | Manager name", "June | June", "June", false)]
    [InlineData("Code | City", "June | Pine", "June", false)]
    public void FollowsNamedColumnsAcrossLayouts(string header, string east, string name, bool valid)
    {
        const string west = "Pine | June | ready | Blue";
        var sources = new Dictionary<SourceId, WorkSource>
        {
            [SourceId.Create(1, 1)] = new("S1.1", "read_file", "a.txt",
                "City | Name | State | Zone\n" + west, "", true),
            [SourceId.Create(2, 1)] = new("S2.1", "read_file", "b.txt", header + "\r\n" + east, "", true)
        };
        var evidence = new WorkEvidence { Claims = [new(west, west, "S1.1"), new(east, east, "S2.1")] };
        var draft = new WorkDraft($"Result: {name}\n{west}\n{east}", evidence, "");
        const string goal = "Which supplier is eligible? Give the name.";
        string[] required = ["a.txt", "b.txt"];
        Assert.Equal(valid, WorkEntities.Supported(goal, draft, required, sources));
        Assert.False(WorkEntities.Supported(goal, draft with { Answer = draft.Answer + "\nJune | extra" },
            required, sources));
        var partial = evidence with { Claims = [new(west, "Pine | June", "S1.1"), new(east, east, "S2.1")] };
        Assert.False(WorkEntities.Supported(goal, draft with { Evidence = partial }, required, sources));
    }

    [Theory]
    [InlineData("Heath", "Bud | booth | Heath", true)]
    [InlineData("heath", "Bud | booth | Heath", true)]
    [InlineData("Heath", "Bud | booth | Heathland", false)]
    [InlineData("Heath", "Heath | booth | Lake", false)]
    [InlineData("Palm", "Palm | booth | Lake", true)]
    [InlineData("Palm", "Bud | booth | Heath", false)]
    public void ChecksNamesInTheSameColumnAcrossCitedRecords(string name, string east, bool valid)
    {
        const string west = "Palm | available | Heath";
        const string goal = "Какой зал подходит? Укажи название.";
        var sources = new Dictionary<SourceId, WorkSource>
        {
            [SourceId.Create(1, 1)] = new("S1.1", "read_file", "a.txt", west, "", true),
            [SourceId.Create(2, 1)] = new("S2.1", "read_file", "b.txt", east, "", true)
        };
        var evidence = new WorkEvidence { Claims = [new(west, west, "S1.1"), new(east, east, "S2.1")] };
        var draft = new WorkDraft($"Ответ: {name}\n{west}\n{east}", evidence, "");
        string[] files = ["a.txt", "b.txt"];
        Assert.Equal(valid, WorkEntities.Supported(goal, draft, files, sources));
        Assert.True(WorkEntities.Supported("Compare the records", draft, files, sources));
        Assert.False(WorkEntities.Supported(goal, draft with { Answer = draft.Answer + "\nX | Y | Z" },
            files, sources));
        var partial = evidence with { Claims = [new(west, "Heath", "S1.1"), new(east, east, "S2.1")] };
        Assert.False(WorkEntities.Supported(goal, draft with { Evidence = partial }, files, sources));
    }

    [Theory]
    [InlineData("Result: yes\r\nWest\r\nEast", "East", true)]
    [InlineData("Result: yes\nWest\nEast", "West", false)]
    [InlineData("Result: yes\nWest\nWest", "West", false)]
    [InlineData("Result: yes\nWest\nWest", "East", false)]
    [InlineData("Result: yes\nWest\nEast!", "East", false)]
    [InlineData("Result: yes\nWest", "East", false)]
    [InlineData("Result: 35\nWest\nEast", "East", false)]
    [InlineData("Result: yes\nWest\nEast\nExtra", "East", false)]
    public void RecoversOnlyUniqueExactRowsFromSeparateObservations(string template, string east, bool valid)
    {
        var item = new WorkItem
        {
            Name = "verify",
            Goal = "Use west.txt and east.txt",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Files = [new("west.txt", "w"), new("east.txt", "e")],
            Validate = true,
            Steps = ["Read west", "Read east", "Decide"],
            Results = ["West", east],
            Evidence =
            [
                new WorkEvidence
                {
                    Step = 1, Sources = [new("S1.1", "read_file", "west.txt", "West", "", true)],
                    Facts = [new("F1.1", "S1.1", "West")]
                },
                new WorkEvidence
                {
                    Step = 2, Sources = [new("S2.1", "read_file", "east.txt", east, "", true)],
                    Facts = [new("F2.1", "S2.1", east)]
                }
            ]
        };
        var evidence = new WorkEvidence { Step = 3 };
        string response = JsonSerializer.Serialize(new { template, fulfilled = true });
        var draft = WorkTemplate.Render(item, response, evidence);
        Assert.Equal(valid, draft is not null);
        if (draft is not null)
        {
            Assert.True(draft.Evidence.RecoveredRows);
            Assert.Equal("accept", WorkValidation.Check(item, draft));
            Assert.Equal("Missing evidence from extra.txt", WorkValidation.Check(item with
            {
                Files = [.. item.Files, new("extra.txt", "x")],
                Goal = item.Goal + " and extra.txt"
            }, draft));
        }
    }

    [Theory]
    [InlineData("Remaining: {F2.1} from {F1.1}", "accept")]
    [InlineData("From {F1.1} we have {F2.1} remaining.", "accept")]
    [InlineData("Remaining: {F2.1}", "Missing evidence from west.txt")]
    [InlineData("Just {F1.1}", "Missing calculated result")]
    [InlineData("Remaining: 76 from {F1.1}", null)]
    [InlineData("Remaining: {F3.1} from {F1.1}", null)]
    [InlineData("Remaining: {F2.1} from {bad}", null)]
    public void RendersOnlyCommittedFactsAndRequiresTheCalculationAndInput(string template, string? expected)
    {
        const string row = "Lime | approved capacity | 203";
        var item = new WorkItem
        {
            Name = "verify",
            Goal = "Use west.txt",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Files = [new("west.txt", "w")],
            Validate = true,
            Steps = ["Read", "Compute", "Report"],
            Results = [row, "76"],
            Evidence =
            [
                new WorkEvidence
                {
                    Step = 1, Sources = [new("S1.1", "read_file", "west.txt", row, "", true)],
                    Facts = [new("F1.1", "S1.1", row)]
                },
                new WorkEvidence
                {
                    Step = 2, Sources = [new("S2.1", "calculator", "formula", "76", "203 - 127 = 76")],
                    Facts = [new("F2.1", "S2.1", "76")]
                }
            ]
        };
        var evidence = new WorkEvidence { Step = 3 };
        var draft = WorkTemplate.Render(item, JsonSerializer.Serialize(new { template, fulfilled = true }), evidence);
        Assert.Equal(expected, draft is null ? null : WorkValidation.Check(item, draft));
        Assert.Null(WorkTemplate.Render(item, JsonSerializer.Serialize(new { template, fulfilled = false }), evidence));
        if (expected == "accept")
        {
            Assert.Contains(row, draft!.Answer);
            Assert.Contains("76", draft.Answer);
            Assert.DoesNotContain("{F", draft.Answer);
        }
    }

    [Fact]
    public async Task RecordsTheSelectedFileForEachReadAsync()
    {
        string[] files = ["a.txt", "b.txt"];
        files = files.Select(name => Path.Combine(_root.FullName, name)).ToArray();
        foreach (var file in files)
        {
            await File.WriteAllTextAsync(file, Path.GetFileName(file));
        }
        var handler = new ScriptedHandler(PLAN, Complete("one", Call("a", "read_file", "{}"),
            Call("switch", "select_attachment", """{"number":2}""")),
            Complete("two", Call("b", "read_file", "{}")), Complete("done", Message("Read")),
            Complete("report", Message("Summary")));
        using var host = Build(handler);
        await host.StartAsync();
        var result = await host.Services.GetRequiredService<IWorkEngine>()
            .StartAsync("multi", "read both", files, false, false, null, default);
        Assert.Equal(["a.txt", "b.txt"], result.Evidence[0].Sources.Select(s => s.Origin).ToArray());
        await host.StopAsync();
    }

    [Fact]
    public async Task AppliesApprovedKnowledgeSkillAndNotesAcrossThePlanAsync()
    {
        var skill = _root.CreateSubdirectory("review-metrics");
        string path = Path.Combine(_root.FullName, "library.txt");
        await File.WriteAllTextAsync(path, "Dispatch registry supply code BlueHarbor");
        await File.WriteAllTextAsync(Path.Combine(skill.FullName, "SKILL.md"), """
            ---
            name: review-metrics
            description: Analyze dispatches.
            ---
            Check the denominator twice.
            """);
        var handler = new ScriptedHandler(PLAN, Complete("one", Message("First")), Complete("two", Message("Final")));
        using var host = Build(handler);
        await host.StartAsync();
        var memory = host.Services.GetRequiredService<IMemoryWorkspace>();
        memory.SelectProfile("dispatch");
        memory.Add("fact", "Dispatch registry requires SteelSummary");
        memory.SelectProfile(null);
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var item = await engine.CreateAsync("research", "Dispatch registry supply", new WorkSetup
        {
            Knowledge = [path],
            Skill = skill.FullName,
            Profile = "dispatch"
        }, null, default);
        Assert.Equal(WorkState.Completed, item.State);
        Assert.Null(memory.ActiveProfile);
        Assert.All(handler.Requests, request =>
        {
            Assert.Contains("SteelSummary", request.ToString());
            Assert.Contains("denominator", request.ToString());
            Assert.Contains("BlueHarbor", request.ToString());
        });
        Assert.DoesNotContain("SteelSummary", WorkCommand.Statistics(item));
        await host.StopAsync();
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
            State = WorkState.Running, Attempt = attempt, Approval = stale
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

    [Theory]
    [InlineData("body = '{'")]
    [InlineData("body = json_set(body, '$.Name', 'other')")]
    [InlineData("body = json_set(body, '$.Steps', json('[null]'))")]
    [InlineData("body = json_set(body, '$.ReviewPlan', json('true'))")]
    [InlineData("frequency = 'invalid'")]
    [InlineData("due = -1")]
    public async Task CorruptTriggerCannotStarveAHealthyPlanAsync(string damage)
    {
        using var host = Build(new ScriptedHandler(PLAN, PLAN, Complete("a", Message("One")),
            Complete("b", Message("Two"))));
        await host.StartAsync();
        var store = host.Services.GetRequiredService<IWorkStore>();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var due = DateTimeOffset.UtcNow.AddMinutes(-1);
        foreach (var name in new[] { "broken", "healthy" })
        {
            await engine.StartAsync(name, "Check", [], false, true, null, default);
            store.Schedule(new WorkSchedule(name, due, "once", name == "broken" ? 9 : 1));
        }
        using var db = new SqliteConnection($"Data Source={_root.FullName}/tasks-v1.sqlite;Pooling=False");
        db.Open();
        using var sql = db.CreateCommand();
        sql.CommandText = $"UPDATE schedules SET {damage} WHERE name = 'broken'";
        Assert.Equal(1, sql.ExecuteNonQuery());
        using var worker = ActivatorUtilities.CreateInstance<ScheduleWorker>(host.Services, TimeProvider.System);
        Assert.True(await worker.DispatchAsync(default));
        Assert.False(await worker.DispatchAsync(default));
        Assert.Equal(WorkState.Completed, Assert.Single(store.List(), t => t.ScheduledBy == "healthy").State);
        Assert.Equal("broken", Assert.Single(store.InspectSchedules().Unreadable));
        sql.CommandText = "SELECT COUNT(*) FROM reservations";
        Assert.Equal(1L, sql.ExecuteScalar());
        store.Unschedule("broken");
        Assert.Empty(store.InspectSchedules().Unreadable);
        await host.StopAsync();
    }

    [Fact]
    public void ReservesPriorityJobsAtomicallyAndSkipsMissedIntervals()
    {
        var limits = new WorkOptions
        {
            Root = _root.FullName,
            MaxRequests = 5,
            DailyRequests = 5,
            MonthlyRequests = 10
        };
        using var storeServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(limits))).BuildServiceProvider();
        var store = storeServices.GetRequiredService<IWorkStore>();
        var repository = storeServices.GetRequiredService<IWorkRepository>();
        var queue = storeServices.GetRequiredService<IWorkDispatcher>();
        var now = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
        foreach (var name in new[] { "slow", "urgent" })
        {
            repository.Create(new WorkItem
            {
                Name = name,
                Goal = "Run",
                Model = "m",
                Provider = "local",
                Policy = WorkExecutionPolicy.Capture(new()),
                Limits = limits,
                State = WorkState.Paused,
                Steps = ["Read"]
            });
            store.Schedule(new WorkSchedule(name, now.AddDays(-15), name == "urgent" ? "weekly" : "once",
                name == "urgent" ? 9 : 0));
        }
        var first = queue.Take(now)!;
        Assert.Equal("urgent", first.ScheduledBy);
        Assert.Equal(now.AddDays(6), store.Schedules().Single(row => row.Name == "urgent").Due);
        using var reopenedServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(Options.Create(limits))).BuildServiceProvider();
        var reopened = reopenedServices.GetRequiredService<IWorkStore>();
        var reopenedQueue = reopenedServices.GetRequiredService<IWorkDispatcher>();
        Assert.Null(reopenedQueue.Take(now));
        Assert.Equal("slow", reopenedQueue.Take(now.AddDays(1))!.ScheduledBy);
        Assert.Null(reopenedQueue.Take(now.AddDays(7)));
        Assert.NotNull(reopenedQueue.Take(now.AddMonths(1)));
        reopened.Unschedule("urgent");
        Assert.Empty(store.Schedules());
    }

    [Fact]
    public void ReopensInterruptedScheduleWithoutReusingConsentOrShiftingUtcCadence()
    {
        var settings = Options.Create(new WorkOptions { Root = _root.FullName });
        using var storeServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(settings)).BuildServiceProvider();
        var store = storeServices.GetRequiredService<IWorkStore>();
        var repository = storeServices.GetRequiredService<IWorkRepository>();
        var queue = storeServices.GetRequiredService<IWorkDispatcher>();
        var leases = storeServices.GetRequiredService<IWorkLease>();
        var due = new DateTimeOffset(2027, 3, 27, 9, 0, 0, TimeSpan.FromHours(1));
        repository.Create(new WorkItem
        {
            Name = "daily",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Policy = WorkExecutionPolicy.Capture(new()),
            Limits = settings.Value,
            State = WorkState.Paused,
            Steps = ["Read"]
        });
        var schedule = new WorkSchedule("daily", due, "daily", 1);
        repository.Change(schedule.Name, item => item with { ReviewPlan = true });
        Assert.False(store.Get(schedule.Name).CanSchedule);
        Assert.Throws<InvalidOperationException>(() => store.Schedule(schedule));
        Assert.Empty(store.Schedules());
        Assert.True(store.Edit(schedule.Name, ["Read"]).CanSchedule);
        store.Schedule(schedule);
        var run = queue.Take(due)!;
        var pending = new WorkApproval(Guid.NewGuid(), "local/update", "{}");
        using (leases.Acquire(run.Name))
        {
            repository.Change(run.Name, item => item with { State = WorkState.Running, Approval = pending });
        }

        using var reopenedServices = AgentHost.RegisterStorage(new ServiceCollection()
            .AddSingleton(settings)).BuildServiceProvider();
        var reopened = reopenedServices.GetRequiredService<IWorkStore>();
        var reopenedQueue = reopenedServices.GetRequiredService<IWorkDispatcher>();
        var interrupted = reopened.Get(run.Name);
        Assert.Equal(WorkState.Paused, interrupted.State);
        Assert.Null(interrupted.Approval);
        Assert.Throws<InvalidOperationException>(() => reopened.Decide(run.Name, pending.Id, true));
        var tomorrow = due.AddDays(1).ToOffset(TimeSpan.FromHours(2));
        Assert.Equal(10, tomorrow.Hour);
        Assert.Equal(tomorrow.UtcDateTime, Assert.Single(reopened.Schedules()).Due.UtcDateTime);
        Assert.Null(reopenedQueue.Take(tomorrow.AddHours(-1)));
        var next = reopenedQueue.Take(tomorrow)!;
        Assert.NotEqual(run.Name, next.Name);
        Assert.Null(next.Approval);
        Assert.Null(reopenedQueue.Take(tomorrow));
    }

    [Theory]
    [InlineData(ToolPermission.Deny, ToolPermission.Allow, false)]
    [InlineData(ToolPermission.Allow, ToolPermission.Deny, false)]
    [InlineData(ToolPermission.RequireApproval, ToolPermission.Allow, false)]
    [InlineData(ToolPermission.Allow, ToolPermission.Allow, true)]
    public async Task ScheduledSearchRequiresBothHostsAsync(ToolPermission saved, ToolPermission current, bool enabled)
    {
        static RunOptions Policy(ToolPermission value) =>
            new() { AgentPolicies = new AgentPolicies { WebSearch = value } };

        using var creator = WorkFixture.Create(_root.FullName, new ScriptedHandler(PLAN), run: Policy(saved));
        await creator.StartAsync();
        var engine = creator.Services.GetRequiredService<IWorkEngine>();
        var store = creator.Services.GetRequiredService<IWorkStore>();
        await engine.StartAsync("scheduled", "Research", [], true, true, null, default);
        store.Schedule(new WorkSchedule("scheduled", DateTimeOffset.UtcNow.AddMinutes(-1), "once", 1));
        var handler = new ScriptedHandler(Complete("one", Message("First")), Complete("two", Message("Done")));
        using var other = WorkFixture.Create(_root.FullName, handler, run: Policy(current));
        await other.StartAsync();
        using var worker = ActivatorUtilities.CreateInstance<ScheduleWorker>(other.Services, TimeProvider.System);
        Assert.True(await worker.DispatchAsync(default));
        Assert.Equal(enabled, handler.Requests[0].GetProperty("tools").GetRawText().Contains("web_search"));
    }

    [Fact]
    public async Task PlanningChargesCountAgainstHostTokensAsync()
    {
        var handler = new ScriptedHandler(PLAN);
        using var host = WorkFixture.Create(_root.FullName, handler, run: new RunOptions { MaxTokens = 7 });
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            engine.StartAsync("bounded", "Compute", [], false, false, null, default));
        Assert.Single(handler.Requests);
        var item = host.Services.GetRequiredService<IWorkStore>().Get("bounded");
        Assert.Equal(0, item.Budget.Tokens);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneToolCallIsSharedAcrossStepsAsync(bool pause)
    {
        var handler = new ScriptedHandler(PLAN, Calculate(), Complete("first", Message("Six")),
            Complete("final", Message("Done")));
        var limits = new RunOptions { AgentPolicies = new AgentPolicies { MaxToolCalls = 1 } };
        using var host = WorkFixture.Create(_root.FullName, handler, run: limits);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var store = host.Services.GetRequiredService<IWorkStore>();
        var item = await engine.StartAsync("bounded", "Compute", [], true, false, snapshot =>
        {
            if (pause && snapshot.State == WorkState.Running && snapshot.Tools == 1 && snapshot.Results.IsEmpty)
            {
                store.Pause(snapshot.Name);
            }
        }, default);
        if (pause)
        {
            Assert.Equal(WorkState.Paused, item.State);
            using var next = WorkFixture.Create(_root.FullName, handler);
            await next.StartAsync();
            item = await next.Services.GetRequiredService<IWorkEngine>().ContinueAsync("bounded", false, null, default);
        }
        Assert.Equal(WorkState.Completed, item.State);
        Assert.Equal(1, item.Tools);
        Assert.False(handler.Requests[^1].TryGetProperty("tools", out var tools) && tools.GetArrayLength() > 0);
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
            host.Services.GetRequiredService<IWorkDispatcher>(),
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

    private static string Calculate() => Complete("calc", Call("calc", SimpleAgent.Models.Tools.ToolNames.CALCULATOR,
        """{"operation":"multiply","left":2,"right":3}"""));

    private static string Finding(string id, string source, string quote, string answer = "Total 6") =>
        Complete(id, Message(JsonSerializer.Serialize(new
        {
            answer,
            fulfilled = true,
            claims = new[] { new { claim = answer, source, quote } },
            conflicts = Array.Empty<string>(),
            questions = Array.Empty<string>(),
            assumptions = Array.Empty<string>()
        })));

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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task JoinsTextWithinOneMessageButRejectsTwoObjectsAsync(bool split)
    {
        var response = JsonNode.Parse(PLAN)!;
        var content = response["output"]![0]!["content"]!.AsArray();
        var part = content[0]!.DeepClone();
        if (split)
        {
            content[0]!["text"] = "{\"steps\":[\"Com";
            part["text"] = "pute\",\"Explain\"]}";
        }
        content.Add(part);
        var handler = new ScriptedHandler(response.ToJsonString(), PLAN.Replace("Compute", "Repair"));
        using var host = Build(handler);
        await host.StartAsync();
        var result = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("checked", "Compute", [], false, true, null, default);
        Assert.Equal(split ? "Compute" : "Repair", result.Steps[0]);
        Assert.Equal(split ? 1 : 2, result.Requests);
        if (!split)
        {
            Assert.Equal(1, result.Timeline[0].PlanIssue?.Messages);
            Assert.Equal(2, result.Timeline[0].PlanIssue?.Blocks);
        }
        await host.StopAsync();
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public async Task CorrectsMalformedCheckedPlansOnceWithinBudgetAsync(bool repair, int budget)
    {
        string broken = PLAN.Replace("Compute", "private-malformed").Replace("{\\\"steps", "[\\\"steps");
        var handler = new ScriptedHandler(broken, PLAN);
        using var host = Build(handler, budget);
        await host.StartAsync();
        var result = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("checked", "Compute", [], false, true, null, default);
        Assert.Equal(repair ? WorkState.Paused : WorkState.NeedsReview, result.State);
        Assert.Equal(budget, result.Requests);
        Assert.Equal(budget, handler.Requests.Count);
        Assert.Equal(budget * 7, result.Tokens);
        Assert.Equal(repair ? 1 : 0, result.Repairs);
        Assert.All(result.Timeline, row => Assert.True(row.Planning));
        var format = handler.Requests[0].GetProperty("text").GetProperty("format");
        Assert.Equal("plan_json", result.Timeline[0].PlanIssue?.Code);
        Assert.Equal(0L, result.Timeline[0].PlanIssue?.Line);
        Assert.True(result.Timeline[0].PlanIssue?.Byte > 0);
        Assert.DoesNotContain("private-malformed", WorkCommand.Statistics(result));
        Assert.Equal("research_steps", format.GetProperty("name").GetString());
        Assert.True(format.GetProperty("strict").GetBoolean());
        var variants = format.GetProperty("schema").GetProperty("properties").GetProperty("steps")
            .GetProperty("items").GetProperty("anyOf");
        Assert.Equal(4, variants.GetArrayLength());
        var calculation = variants.EnumerateArray().Select(v => v.GetProperty("properties"))
            .Single(p => p.TryGetProperty("operation", out _));
        foreach (string field in new[] { "left", "right" })
        {
            var ids = calculation.GetProperty(field).GetProperty("enum").EnumerateArray()
                .Select(id => id.GetString()).ToArray();
            Assert.Equal(48, ids.Distinct().Count());
            Assert.Contains("F1.1", ids);
            Assert.Contains("F6.8", ids);
            Assert.DoesNotContain("F7.1", ids);
            Assert.DoesNotContain("{F1.1}", ids);
        }
        Assert.All(variants.EnumerateArray(), schema =>
        {
            Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
            Assert.Equal(schema.GetProperty("properties").EnumerateObject().Select(p => p.Name),
                schema.GetProperty("required").EnumerateArray().Select(p => p.GetString()));
        });
        if (repair)
        {
            Assert.DoesNotContain("private-malformed", handler.Requests[1].ToString());
            Assert.Equal(["Compute", "Explain"], result.Steps.ToArray());
        }
        await host.StopAsync();
    }

    [Theory]
    [InlineData("[calc:wrong F1.1 F1.1]", "formula_syntax")]
    [InlineData("[calc:add F1.1 F2.1]", "formula_reference")]
    [InlineData("[file:private.txt] Read", "file_binding")]
    public async Task PersistsBothPlanningFailuresWithoutResponseTextAsync(string instruction, string code)
    {
        string rejected = PLAN.Replace("Compute", "private-step").Replace("Explain", instruction + "\\\",\\\"Report");
        var handler = new ScriptedHandler(rejected, rejected);
        using var host = Build(handler);
        await host.StartAsync();
        await Assert.ThrowsAsync<InvalidDataException>(() => host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("issue", "Goal", [], false, true, null, default));
        var job = host.Services.GetRequiredService<IWorkStore>().Get("issue");
        Assert.Equal(2, job.Rejections);
        Assert.Equal(1, job.Repairs);
        Assert.Equal(new WorkFailure("planning", 2, 2, code, 0), job.Failure);
        Assert.All(job.Timeline, row => Assert.Equal(new WorkPlanIssue(code, 2), row.PlanIssue));
        Assert.Contains(code, handler.Requests[1].ToString());
        Assert.DoesNotContain("private", handler.Requests[1].ToString());
        Assert.DoesNotContain("private", WorkCommand.Statistics(job));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("""{"kind":"research","instruction":"Read","parallel":true}""", "parallel_group")]
    [InlineData("""{"kind":"read","file":"a","instruction":"Read","parallel":false}""", "file_binding")]
    [InlineData("""{"kind":"answer","instruction":"Early"}""", "answer_position")]
    [InlineData("""{"kind":"research","instruction":"[file:b] Read","parallel":false}""", "step_shape")]
    [InlineData("""{"kind":"research","instruction":"Read","parallel":false,"extra":1}""", "step_shape")]
    [InlineData("""{"kind":"calculate","operation":"divide","left":"F2.1","right":"F1.1"}""", "formula_reference")]
    public void RejectsInvalidTypedSteps(string step, string expected)
    {
        var item = new WorkItem
        {
            Name = "typed",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Validate = true
        };
        var json = """{"steps":[""" + step + """,{"kind":"answer","instruction":"Done"}]}""";
        var error = Assert.Throws<InvalidDataException>(() => WorkPlanner.Parse(item, json));
        Assert.Equal(new WorkPlanIssue(expected, 1), WorkPlanIssue.From(error));
    }

    [Theory]
    [InlineData(true, "Read credit", "Read Maya", 1)]
    [InlineData(false, "Read Maya", "Read Mayan", 2)]
    [InlineData(true, "Read Maya", "Read Maya", 0)]
    public void ChecksSharedSubjectBeforeStartingOperandReads(bool parallel, string west, string east, int missing)
    {
        var item = new WorkItem
        {
            Name = "typed",
            Goal = "Subtract payment to Maya from Maya's credit.",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Files = [new("Maya.pdf", "w"), new("east.pdf", "e")],
            Validate = true,
            Parallel = parallel
        };
        object[] steps =
        [
            new { kind = "read", file = "Maya.pdf", instruction = west, parallel = false },
            new { kind = "read", file = "east.pdf", instruction = east, parallel },
            new { kind = "calculate", operation = "subtract", left = "F1.1", right = "F2.1" },
            new { kind = "answer", instruction = "Report" }
        ];
        string json = JsonSerializer.Serialize(new { steps });
        Assert.Equal(4, WorkPlanner.Parse(item with { Goal = "Compare Maya's credit to Iris" }, json).Length);
        if (missing == 0)
        {
            Assert.Equal(4, WorkPlanner.Parse(item, json).Length);
            return;
        }
        var error = Assert.Throws<InvalidDataException>(() => WorkPlanner.Parse(item, json));
        Assert.Equal(new WorkPlanIssue("read_subject", missing), WorkPlanIssue.From(error));
    }

    [Theory]
    [InlineData("Compare the night piers", false, true)]
    [InlineData("Сравни причалы", false, true)]
    [InlineData("Compare the night piers", true, false)]
    [InlineData("Find the missing records", false, false)]
    public void FoldsOnlyTheFinalLocalComparisonIntoTheAnswer(string instruction, bool web, bool combine)
    {
        var item = new WorkItem
        {
            Name = "typed",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Files = [new("west.pdf", "w"), new("east.pdf", "e")],
            Validate = true,
            Parallel = true,
            Web = web
        };
        object[] steps =
        [
            new { kind = "read", file = "west.pdf", instruction = "West", parallel = false },
            new { kind = "read", file = "east.pdf", instruction = "East", parallel = true },
            new { kind = "research", instruction, parallel = false },
            new { kind = "answer", instruction = "Report the decision" }
        ];
        var plan = WorkPlanner.Parse(item, JsonSerializer.Serialize(new { steps }));
        Assert.Equal(combine ? 3 : 4, plan.Length);
        Assert.Equal("+ [file:east.pdf] East", plan[1]);
        Assert.Equal(combine ? instruction + " Report the decision" : "Report the decision", plan[^1]);
    }

    [Theory]
    [InlineData("F1.1", "F2.1", null)]
    [InlineData("F1.2", "F2.1", "formula_reference")]
    [InlineData("F1.1", "F2.2", "formula_reference")]
    [InlineData("{F1.1}", "F2.1", "formula_left")]
    [InlineData("F1.1", "2", "formula_right")]
    public void LimitsReplannedOperandsToCommittedFactsAndPriorProducers(string left, string right, string? code)
    {
        var item = new WorkItem
        {
            Name = "typed",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Validate = true,
            Steps = ["Read", "Answer"],
            Results = ["12"],
            Evidence = [new WorkEvidence { Step = 1, Facts = [new("F1.1", "S1.1", "12")] }]
        };
        object[] steps =
        [
            new { kind = "calculate", operation = "add", left = "F1.1", right = "F1.1" },
            new { kind = "calculate", operation = "divide", left, right },
            new { kind = "answer", instruction = "Finish" }
        ];
        string json = JsonSerializer.Serialize(new { steps });
        if (code is null)
        {
            Assert.Equal("[calc:divide F1.1 F2.1]", WorkPlanner.Parse(item, json)[2]);
            return;
        }
        var error = Assert.Throws<InvalidDataException>(() => WorkPlanner.Parse(item, json));
        Assert.Equal(new WorkPlanIssue(code, 3), WorkPlanIssue.From(error));
    }

    [Theory]
    [InlineData("\uFEFF{\"steps\":[\"Read\",],}")]
    [InlineData("```\n{\"steps\":[\"Read\"]}\n```")]
    [InlineData("```JSON\n{\"steps\":[{\"kind\":\"answer\",\"instruction\":\"Read\",},]}\n```")]
    public void AcceptsOnlyHarmlessPlanFormatting(string json)
    {
        var item = new WorkItem
        {
            Name = "check",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions()
        };
        Assert.Equal("Read", Assert.Single(WorkPlanner.Parse(item, json)));
    }

    [Theory]
    [InlineData("""{"steps":["Read"]}{"steps":["Ignore"]}""")]
    [InlineData("""{"steps":["Read" /* hidden */]}""")]
    [InlineData("""{"steps":["Read", """)]
    [InlineData("""Ignore {"steps":["Read"]}""")]
    [InlineData("```json\n{\"steps\":[\"Read\"]}\n```\n```json\n{}\n```")]
    public void RejectsMixedIncompleteAndCommentedPlans(string json)
    {
        var item = new WorkItem
        {
            Name = "check",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions()
        };
        Assert.ThrowsAny<JsonException>(() => WorkPlanner.Parse(item, json));
    }

    [Fact]
    public void ReadsOneFencedPlanAndRejectsExtraInstructions()
    {
        var item = new WorkItem
        {
            Name = "check",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions()
        };
        const string plan = "```json\n{\"steps\":[\"Read\"]}\n```";
        Assert.Equal("Read", Assert.Single(WorkPlanner.Parse(item, plan)));
        Assert.ThrowsAny<JsonException>(() => WorkPlanner.Parse(item, plan + "\nExtra"));
        Assert.Throws<InvalidDataException>(() =>
            WorkPlanner.Parse(item, """{"steps":["Read"],"steps":["Change"]}"""));
    }

    [Fact]
    public async Task SavesUnresolvedCheckpointWithoutLeakingTheMarkerAsync()
    {
        var path = Path.Combine(_root.FullName, "private.txt");
        await File.WriteAllTextAsync(path, "West count");
        var handler = new ScriptedHandler(PLAN, Complete("read", Call("read", "read_file",
            """{"expected_text":"private-marker"}""")), Complete("guess", Message("Guess")),
            Complete("again", Message("Guess again")), Complete("first", Message("Read")),
            Complete("last", Message("Report")));
        using var host = Build(handler);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            engine.StartAsync("failure", "private-goal", [path], false, false, null, default));
        var job = host.Services.GetRequiredService<IWorkStore>().Get("failure");
        Assert.Equal(new WorkFailure("step", 1, 4, "unresolved_checkpoint", 1), job.Failure);
        Assert.DoesNotContain("private", WorkCommand.Statistics(job));
        var resumed = await engine.ContinueAsync("failure", true, null, default);
        Assert.Null(resumed.Failure);
        await host.StopAsync();
    }

    [Fact]
    public async Task InvalidPlanCanBeRetriedWithoutLosingUsageAsync()
    {
        var scripted = new ScriptedHandler(PLAN.Replace("Compute", ""), PLAN,
            Complete("first", Message("42")), Complete("last", Message("Answer")));
        using var host = Build(scripted);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            engine.StartAsync("guide", "Goal", [], false, false, null, default));
        var result = await engine.ContinueAsync("guide", true, null, default);
        Assert.Equal(WorkState.Completed, result.State);
        Assert.Equal(4, result.Requests);
        Assert.Equal(28, result.Tokens);
        await host.StopAsync();
    }

    [Theory]
    [InlineData("start", "a", "--mcp-config", "bad", "goal")]
    [InlineData("resume", "../bad")]
    [InlineData("edit", "demo")]
    [InlineData("start", "job", "--file", "missing")]
    public void RejectsUnsupportedCommands(params string[] args) =>
        Assert.Throws<ArgumentException>(() => Command.Parse(["task", .. args]));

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

    private IHost Build(ScriptedHandler handler, int requests = 24, bool priced = false) =>
        WorkFixture.Create(_root.FullName, handler, requests, priced);

    public void Dispose() => _root.Delete(true);

    private const string PLAN = WorkFixture.PLAN;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    private static readonly TimeSpan _approvalTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan _mcpTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan _parallelTimeout = TimeSpan.FromSeconds(10);
}
