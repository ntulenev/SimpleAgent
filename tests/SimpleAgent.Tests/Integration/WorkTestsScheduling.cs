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
public sealed class WorkTestsScheduling : WorkTestBase
{
    [Fact]
    public void LegacyTurnLimitRequiresAnExplicitReplan()
    {
        using var host = Build(new ScriptedHandler());
        var item = new WorkItem
        {
            Name = "old",
            Goal = "Read",
            Model = "m",
            Provider = "local",
            State = WorkState.Paused,
            Steps = ["Read"],
            Limits = new(),
            Policy = WorkExecutionPolicy.Capture(new RunOptions())
        };
        var body = JsonNode.Parse(WorkSnapshotCodec.Encode(item))!.AsObject();
        body.Remove("SchemaVersion");
        body["Policy"]!.AsObject().Remove("MaxTurns");
        using (var db = new SqliteConnection($"Data Source={_root.FullName}/tasks-v1.sqlite;Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE jobs(name TEXT PRIMARY KEY,body TEXT NOT NULL,updated INTEGER NOT NULL);
                CREATE TABLE schedules(name TEXT PRIMARY KEY,due INTEGER NOT NULL,
                    frequency TEXT NOT NULL,priority INTEGER NOT NULL,body TEXT NOT NULL);
                INSERT INTO jobs VALUES('old',$body,0);
                INSERT INTO schedules VALUES('old',1,'once',2,$body);
                """;
            command.Parameters.AddWithValue("$body", body.ToJsonString());
            command.ExecuteNonQuery();
        }
        var repository = host.Services.GetRequiredService<IWorkRepository>();
        var loaded = Assert.Single(repository.ReadAll().Items);
        Assert.False(loaded.CanSchedule);
        Assert.Empty(host.Services.GetRequiredService<IWorkScheduler>().InspectSchedules().Items);
        var saved = repository.Change("old", value => value);
        Assert.True(repository.Read("old").RequiresTurnReview);
        var upgraded = JsonNode.Parse(WorkSnapshotCodec.Encode(saved))!.AsObject();
        Assert.True(upgraded.Remove("RequiresTurnReview"));
        Assert.Throws<InvalidDataException>(() => WorkSnapshotCodec.Decode(upgraded.ToJsonString(), saved.Name));
        upgraded["SchemaVersion"] = 1;
        var firstVersion = WorkSnapshotCodec.Decode(upgraded.ToJsonString(), saved.Name, 1);
        Assert.False(firstVersion.RequiresTurnReview);
        Assert.False(JsonNode.Parse(WorkSnapshotCodec.Encode(firstVersion))!["RequiresTurnReview"]!.GetValue<bool>());
        upgraded["RequiresTurnReview"] = true;
        Assert.False(WorkSnapshotCodec.Decode(upgraded.ToJsonString(), saved.Name, 1).CanSchedule);
        WorkItem Restart(bool replan) => WorkTransitions.Restart(saved, new ProviderIdentity("local", "m"),
            new RunOptions { MaxTurns = 2 }, new WorkOptions(), false, replan);
        Assert.Throws<InvalidOperationException>(() => Restart(false));
        var plan = Restart(true);
        Assert.True(plan.ReviewPlan);
        Assert.False(plan.RequiresTurnReview);
        Assert.Equal(2, plan.Policy!.MaxTurns);
    }

    [Fact]
    public void InvalidNamesRemainInspectableAfterUpgrade()
    {
        using var db = new SqliteConnection($"Data Source={_root.FullName}/tasks-v1.sqlite;Pooling=False");
        db.Open();
        using var sql = db.CreateCommand();
        sql.CommandText = """
            CREATE TABLE jobs(name TEXT PRIMARY KEY,body TEXT NOT NULL,updated INTEGER NOT NULL);
            CREATE TABLE schedules(name TEXT PRIMARY KEY,due INTEGER NOT NULL,
                frequency TEXT NOT NULL,priority INTEGER NOT NULL,body TEXT NOT NULL);
            INSERT INTO jobs VALUES(NULL,'{}',0);
            INSERT INTO schedules VALUES(NULL,0,'once',1,'{}');
            """;
        sql.ExecuteNonQuery();
        using var services = Storage(_root.FullName);
        var repository = services.GetRequiredService<IWorkRepository>();
        var store = services.GetRequiredService<IWorkStore>();
        repository.Create(new WorkItem
        {
            Name = "valid",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Policy = WorkExecutionPolicy.Capture(new()),
            Limits = new(),
            State = WorkState.Paused,
            Steps = ["Read"]
        });
        store.Schedule(new WorkSchedule("valid", DateTimeOffset.UtcNow, "once", 1));
        Assert.Equal("valid", Assert.Single(store.List()).Name);
        Assert.Equal("valid", Assert.Single(store.Schedules()).Name);
        Assert.Contains("invalid name", Assert.Single(store.Inspect().Unreadable));
        Assert.Contains("invalid name", Assert.Single(store.InspectSchedules().Unreadable));
        sql.CommandText = "UPDATE jobs SET name=NULL WHERE name='valid'";
        Assert.Throws<SqliteException>(() => sql.ExecuteNonQuery());
        sql.CommandText = "SELECT COUNT(*) FROM schedules WHERE name IS NULL";
        Assert.Equal(1L, sql.ExecuteScalar());
    }

    [Fact]
    public void FutureDatabaseRemainsUntouched()
    {
        using var db = new SqliteConnection($"Data Source={_root.FullName}/tasks-v1.sqlite;Pooling=False");
        db.Open();
        using var sql = db.CreateCommand();
        sql.CommandText = "PRAGMA user_version=9";
        sql.ExecuteNonQuery();
        using var host = Build(new ScriptedHandler());
        var repository = host.Services.GetRequiredService<IWorkRepository>();
        Assert.Throws<InvalidDataException>(() => repository.ReadAll());
        Assert.Throws<InvalidDataException>(() => repository.Change("job", value => value));
        sql.CommandText = "SELECT COUNT(*) FROM sqlite_master";
        Assert.Equal(0L, sql.ExecuteScalar());
        sql.CommandText = "PRAGMA user_version";
        Assert.Equal(9L, sql.ExecuteScalar());
    }

    [Fact]
    public void UpgradedScheduleCanOnlyBeRemovedFromCurrentView()
    {
        var item = new WorkItem
        {
            Name = "old",
            Goal = "Read",
            Model = "m",
            Provider = "local",
            State = WorkState.Paused,
            Steps = ["Read"],
            Limits = new(),
            Policy = WorkExecutionPolicy.Capture(new RunOptions())
        };
        using (var db = new SqliteConnection($"Data Source={_root.FullName}/tasks-v1.sqlite;Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE jobs(name TEXT PRIMARY KEY,body TEXT NOT NULL,updated INTEGER NOT NULL);
                CREATE TABLE schedules(name TEXT PRIMARY KEY,due INTEGER NOT NULL,
                    frequency TEXT NOT NULL,priority INTEGER NOT NULL,body TEXT NOT NULL);
                INSERT INTO jobs VALUES('old',$body,0);
                INSERT INTO schedules VALUES('old',1,'once',2,$body);
                """;
            command.Parameters.AddWithValue("$body", WorkSnapshotCodec.Encode(item));
            command.ExecuteNonQuery();
        }
        using var firstHost = Storage(_root.FullName);
        using var secondHost = Storage(_root.FullName);
        var first = firstHost.GetRequiredService<IWorkScheduler>();
        var second = secondHost.GetRequiredService<IWorkScheduler>();
        var reviewed = Assert.Single(first.InspectSchedules().Items);
        second.Schedule(reviewed, item);
        Assert.Throws<InvalidOperationException>(() => first.Unschedule(reviewed));
        first.Unschedule(Assert.Single(first.InspectSchedules().Items));
        Assert.Empty(second.InspectSchedules().Items);
    }

    [Fact]
    public async Task PaidActionsRejectChangesSinceConfirmationAsync()
    {
        var handler = new ScriptedHandler(PLAN);
        using var host = Build(handler);
        await host.StartAsync();
        var store = host.Services.GetRequiredService<IWorkStore>();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var viewed = await engine.StartAsync("paid", "Check", [], false, true, null, default);
        Assert.NotEqual(Guid.Empty, viewed.Attempt);
        var trigger = new WorkSchedule(viewed.Name, DateTimeOffset.UtcNow, "once", 1);
        store.Schedule(trigger, viewed);
        var updated = store.Edit(viewed, ["Changed"]);
        Assert.Throws<InvalidOperationException>(() => store.Schedule(trigger with { Priority = 9 }, viewed));
        Assert.Equal(trigger, Assert.Single(store.Schedules()));
        foreach (bool replan in new[] { true, false })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                engine.ResumeReviewedAsync(viewed, replan, null, default));
        }
        Assert.Single(handler.Requests);
        store.Schedule(trigger with { Priority = 2 }, updated);
        Assert.Throws<InvalidOperationException>(() => store.Cancel(viewed));
        var first = Assert.Single(store.Schedules());
        store.Schedule(trigger with { Priority = 2 }, updated);
        Assert.Throws<InvalidOperationException>(() => store.Unschedule(first));
        var repository = host.Services.GetRequiredService<IWorkRepository>();
        var active = repository.Change(updated.Name, item => item with
        {
            State = WorkState.Running,
            Attempt = Guid.NewGuid()
        });
        var next = repository.Change(updated.Name, item => item with { Attempt = Guid.NewGuid() });
        Assert.Throws<InvalidOperationException>(() => store.Cancel(active));
        repository.Change(updated.Name, item => item with { Elapsed = TimeSpan.FromSeconds(1) });
        Assert.Equal(WorkState.Cancelled, store.Cancel(next).State);
        Assert.Equal(2, Assert.Single(store.Schedules()).Priority);
        await host.StopAsync();
    }

    [Theory]
    [InlineData("body = '{'")]
    [InlineData("body = json_set(body, '$.Name', 'other')")]
    [InlineData("body = json_set(body, '$.Steps', json('[null]'))")]
    [InlineData("body = json_set(body, '$.ReviewPlan', json('true'))")]
    [InlineData("body = json_set(body, '$.Steps[0]', '[calc:invalid]')")]
    [InlineData("frequency = 'invalid'")]
    [InlineData("due = -1")]
    [InlineData("due = 'bad'")]
    [InlineData("priority = 'invalid'")]
    [InlineData("priority = 1.5")]
    [InlineData("priority = x'00'")]
    [InlineData("priority = 4294967297")]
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

    [Theory]
    [InlineData("-2", "1")]
    [InlineData("'bad'", "1")]
    [InlineData("1", "'invalid'")]
    [InlineData("1.5", "1")]
    public void InvalidReservationsBlockDispatchWithoutAdvancingTheTrigger(string calls, string started)
    {
        using var services = Storage(_root.FullName);
        var repository = services.GetRequiredService<IWorkRepository>();
        var store = services.GetRequiredService<IWorkStore>();
        var queue = services.GetRequiredService<IWorkDispatcher>();
        var now = DateTimeOffset.MinValue.AddDays(1);
        repository.Create(new WorkItem
        {
            Name = "due",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Policy = WorkExecutionPolicy.Capture(new()),
            Limits = new(),
            State = WorkState.Paused,
            Steps = ["Read"]
        });
        store.Schedule(new WorkSchedule("due", now, "once", 1));
        using var db = new SqliteConnection($"Data Source={_root.FullName}/tasks-v1.sqlite;Pooling=False");
        db.Open();
        using var sql = db.CreateCommand();
        sql.CommandText = $"""
            DROP TRIGGER validate_reservation_INSERT;
            DROP TRIGGER validate_reservation_UPDATE;
            PRAGMA user_version=2;
            INSERT INTO reservations VALUES('broken',{started},{calls});
            """;
        sql.ExecuteNonQuery();
        Assert.Throws<InvalidDataException>(() => queue.Take(now));
        Assert.Single(store.Schedules());
        sql.CommandText = "UPDATE reservations SET calls=-2";
        Assert.Throws<SqliteException>(() => sql.ExecuteNonQuery());
        sql.CommandText = "UPDATE reservations SET calls=0,started=1";
        Assert.Equal(1, sql.ExecuteNonQuery());
        Assert.Equal("due", queue.Take(now)!.ScheduledBy);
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
        var attempt = Guid.NewGuid();
        var pending = new WorkApproval(Guid.NewGuid(), "local/update", "{}") { Attempt = attempt };
        using (leases.Acquire(run.Name))
        {
            repository.Change(run.Name, item => item with
            {
                State = WorkState.Running,
                Attempt = attempt,
                Approval = pending
            });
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
}
