using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Hosting;

namespace AutonomousPilot;

/// <summary>Rehearses worker loss and explicit recovery against a new, offline task database.</summary>
internal static class RestartCheck
{
    internal static async Task RunAsync(string directory, bool child)
    {
        string root = Path.GetFullPath(directory);
        if (Directory.Exists(root) || File.Exists(root))
        {
            throw new ArgumentException("Choose a fresh restart fixture directory.");
        }
        if (!child)
        {
            await InterruptAsync(root);
        }
        await DispatchAsync(root, child);
    }

    internal static Task RecoverGuestAsync()
    {
        if (!OperatingSystem.IsLinux() || !File.ReadAllText("/proc/cmdline").Split((char[]?)null).Contains(GUEST)
            || !File.Exists(Path.Combine(PROFILE, "tasks-v1.sqlite")))
        {
            throw new InvalidOperationException("Recovery requires the isolated reboot rehearsal guest.");
        }
        return DispatchAsync(PROFILE, false);
    }

    private static async Task DispatchAsync(string root, bool child)
    {
        using var transport = new RestartTransport(child);
        using var host = Composition.RestartHost(root, transport);
        using var deadline = new CancellationTokenSource(_timeout);
        var token = deadline.Token;
        await host.StartAsync(token);
        var store = host.Services.GetRequiredService<IWorkStore>();
        var repository = host.Services.GetRequiredService<IWorkRepository>();
        using var worker = ActivatorUtilities.CreateInstance<ScheduleWorker>(host.Services, TimeProvider.System);
        if (child)
        {
            var plan = new WorkItem
            {
                Name = TEMPLATE,
                Goal = "Produce a report",
                Provider = "responses",
                Model = Composition.MODEL,
                Policy = WorkExecutionPolicy.Capture(new()),
                Limits = new WorkOptions { MaxRequests = Composition.LIMIT },
                State = WorkState.Paused,
                Steps = ["Gather", "Summarize"]
            };
            repository.Create(plan);
            repository.Create(plan with { Name = QUEUED, Steps = ["Summarize"] });
            var due = DateTimeOffset.UtcNow.Subtract(_overdue);
            store.Schedule(new WorkSchedule(TEMPLATE, due, "once", 1));
            store.Schedule(new WorkSchedule(QUEUED, due, "once", 0));
            await worker.DispatchAsync(token);
            throw new InvalidOperationException("The child did not reach the interruption point.");
        }

        var copy = store.List().Single(item => item.ScheduledBy == TEMPLATE);
        if (copy.State != WorkState.Paused || copy.Error != "Interrupted" || copy.Approval is not null
            || copy.Results is not [RestartTransport.FIRST] || copy.Requests != STARTED
            || copy.Timeline.Length != STARTED || copy.Timeline[^1].Total is not null
            || store.Schedules() is not [{ Name: QUEUED }] || transport.Calls != 0)
        {
            throw new InvalidDataException("Interrupted work or the consumed trigger was not recovered safely.");
        }

        VerifyReservation(root, copy.Name);
        if (!await worker.DispatchAsync(token) || await worker.DispatchAsync(token)
            || store.Schedules().Count != 0 || transport.Calls != 1
            || store.List().Single(item => item.ScheduledBy == QUEUED) is not
            { State: WorkState.Completed, Results: [RestartTransport.CATCH_UP], Requests: 1 }
            || store.Get(copy.Name).State != WorkState.Paused || store.Get(QUEUED).State != WorkState.Paused)
        {
            throw new InvalidDataException("A fresh worker must dispatch only the remaining schedule, once.");
        }

        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var result = await engine.ContinueAsync(copy.Name, false, null, token);
        if (result.State != WorkState.Completed || result.Results is not [RestartTransport.FIRST, RestartTransport.LAST]
            || result.Requests != STARTED + 1 || transport.Calls != RestartTransport.RECOVERY_CALLS
            || store.List().Count != JOBS
            || store.Get(TEMPLATE).State != WorkState.Paused)
        {
            throw new InvalidDataException("Resume changed committed results, charges, or the template.");
        }
        VerifyReservation(root, copy.Name);
        await host.StopAsync(token);
        Console.WriteLine("Recovered interrupted worker. One catch-up, one manual resume, no repeated step.");
    }

    private static void VerifyReservation(string root, string name)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(root, "tasks-v1.sqlite"),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT calls FROM reservations WHERE name = $name";
        command.Parameters.AddWithValue("$name", name);
        if (command.ExecuteScalar() is not long calls || calls != Composition.LIMIT)
        {
            throw new InvalidDataException("Worker interruption released the outstanding reservation.");
        }
    }

    private static async Task InterruptAsync(string root)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList = { typeof(RestartCheck).Assembly.Location, CHILD, root }
        };
        start.Environment.Remove("OPENAI_API_KEY");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Worker launch failed.");
        using var deadline = new CancellationTokenSource(_timeout);
        try
        {
            await process.WaitForExitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
            throw;
        }
        if (process.ExitCode != RestartTransport.INTERRUPTED)
        {
            throw new InvalidDataException("Expected abrupt exit during the second model request.");
        }
    }

    internal const string CHECK = "--check-restart";
    internal const string CHILD = "--interrupt-fixture";
    private const string TEMPLATE = "restart-check";
    private const int STARTED = 2;
    internal const string RECOVER = "--recover-fixture";
    private const string GUEST = "simpleagent.rehearsal=1";
    private const string PROFILE = "/state/test";
    private const string QUEUED = "queued-check";
    private const int JOBS = 4;
    private static readonly TimeSpan _overdue = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan _timeout = TimeSpan.FromMinutes(1);
}
