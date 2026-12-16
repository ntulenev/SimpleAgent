using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;

namespace AutonomousPilot;

/// <summary>Compares the ordinary runner and both checked task modes in a single bounded round.</summary>
internal static class Program
{
    private static async Task Main(string[] args)
    {
        if (args is [RestartCheck.RECOVER])
        {
            await RestartCheck.RecoverGuestAsync();
            return;
        }
        if (args is [RestartCheck.CHECK or RestartCheck.CHILD, var directory])
        {
            await RestartCheck.RunAsync(directory, args[0] == RestartCheck.CHILD);
            return;
        }
        string? playback = null;
        bool resume = args is [RESUME, _, _];
        bool record = resume || args is [RECORD, _, _];
        bool rescore = args is [RESCORE, _, _, _];
        if (args is [REPLAY or RESCORE, var destination, var suite, var sourceRoot])
        {
            playback = Path.GetFullPath(sourceRoot);
            args = [CHECK, destination, suite];
        }
        if (record)
        {
            args = [LIVE, args[1], args[^1]];
        }
        var cases = args switch
        {
            [CHECK or LIVE, _] => Case.All,
            [CHECK or LIVE, _, FRESH] => Case.Fresh,
            [CHECK or LIVE, _, HOLDOUT] => Case.Holdout,
            [CHECK or LIVE, _, MIXED] => Case.Mixed,
            [CHECK or LIVE, _, RC2] => SecondCandidateSuite.Cases,
            [CHECK or LIVE, _, RC] => ReleaseCandidateSuite.Cases,
            [CHECK or LIVE, _, INDEPENDENT] => IndependentSuite.Cases,
            [CHECK or LIVE, _, QUALIFICATION or ROUTED] => QualificationSuite.Cases,
            [CHECK or LIVE, _, STABILITY] => StabilitySuite.Cases,
            [CHECK or LIVE, _, EVIDENCE] => EvidenceSuite.Cases,
            [CHECK or LIVE, _, CANDIDATE] => CandidateSuite.Cases,
            [CHECK or LIVE, _, ADAPTIVE] => AdaptiveSuite.Cases,
            [CHECK or LIVE, _, RELEASE] => ReleaseSuite.Cases,
            [CHECK or LIVE, _, STRUCTURED] => Case.Structured,
            _ => throw new ArgumentException("Use --check or --live, a new directory and optional suite flag.")
        };
        bool adaptive = cases == AdaptiveSuite.Cases || cases == CandidateSuite.Cases
            || cases == EvidenceSuite.Cases || cases == StabilitySuite.Cases || cases == QualificationSuite.Cases
            || cases == IndependentSuite.Cases || cases == ReleaseCandidateSuite.Cases
            || cases == SecondCandidateSuite.Cases;
        bool release = cases == ReleaseSuite.Cases || adaptive;
        bool routed = args is [CHECK or LIVE, _, ROUTED or INDEPENDENT];
        string[] modes = routed ? [ROUTED_MODE] : _modes;
        int ceiling = release && !routed ? ReleaseSuite.CEILING : Meter.CEILING;
        if (Directory.Exists(args[1]) != resume || resume && !release
            || cases.Length * modes.Length * Composition.LIMIT > ceiling)
        {
            throw new ArgumentException("Check the request ceiling and choose a new output directory.");
        }
        bool live = args[0] == LIVE;
        string root = Directory.CreateDirectory(args[1]).FullName;
        if (release && !resume)
        {
            var routes = adaptive ? cases.ToDictionary(sample => sample.Id, SelectStrategy) : null;
            await ReleaseSuite.VerifyAsync(root, live, cases, routes);
        }
        using var lease = record && release ? RoundJournal.Open(root, resume, args[^1], modes, cases) : null;
        using var report = new StreamWriter(File.Open(Path.Combine(root, "results.jsonl"),
            resume ? FileMode.Create : FileMode.CreateNew))
        {
            AutoFlush = true
        };
        int total = 0;
        foreach (var (index, sample) in cases.Index())
        {
            string source = Directory.CreateDirectory(Path.Combine(root, sample.Id)).FullName;
            string[] paths = release
                ? [Path.Combine(source, sample.WestName), Path.Combine(source, sample.EastName)]
                : sample.WriteFiles(source);
            CheckKey(sample);
            foreach (int offset in Enumerable.Range(0, modes.Length))
            {
                string mode = modes[(index + offset) % modes.Length];
                string name = $"{sample.Id}-{mode}";
                string store = Path.Combine(root, name);
                if (resume && RoundJournal.Restore(store, sample.Id, mode) is { } saved)
                {
                    report.WriteLine(saved);
                    continue;
                }
                Directory.CreateDirectory(store);
                TraceTransport? trace = playback is not null
                    ? new(Path.Combine(playback, name), null, parallel: mode is PARALLEL or ROUTED_MODE)
                    : record ? new(store, new HttpClientHandler { AllowAutoRedirect = false }) : null;
                using var meter = new Meter(live, ceiling, trace);
                using var host = Composition.Build(store, meter, live);
                await host.StartAsync();
                var services = host.Services;
                var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
                if (!live && playback is null)
                {
                    await CheckLimitAsync(services.GetRequiredService<IModelConnection>().Http, meter);
                }
                else
                {
                    await RunAsync(sample, mode, name, services, files, paths, meter, report, store, rescore);
                }
                total += meter.Calls;
                await host.StopAsync();
            }
        }
        if (!live && playback is null)
        {
            await CheckCeilingAsync(total, ceiling);
        }
        Console.Error.WriteLine($"Total requests: {total}. Live: {live}.");
    }

    private static string SelectStrategy(Case sample)
    {
        var setup = new WorkSetup { Adaptive = true, Files = [sample.WestName, sample.EastName] };
        var limits = new WorkOptions { MaxRequests = Composition.LIMIT };
        var run = new SimpleAgent.Logic.RunOptions { MaxTurns = Composition.LIMIT };
        return StrategyName(WorkRoute.Choose(sample.Goal, setup, limits, run)!.Strategy);
    }

    private static string StrategyName(WorkStrategy strategy) =>
        strategy switch
        {
            WorkStrategy.Single => SINGLE,
            WorkStrategy.CheckedSequential => SEQUENTIAL,
            WorkStrategy.CheckedParallel => PARALLEL,
            _ => throw new InvalidDataException("Unknown adaptive strategy.")
        };

    private static async Task RunAsync(Case sample, string mode, string name, IServiceProvider services,
        Attachment[] files, string[] paths, Meter meter, StreamWriter report, string store, bool rescore)
    {
        var runner = services.GetRequiredService<IAgentRunner>();
        var engine = services.GetRequiredService<IWorkEngine>();
        var task = AgentTask.ForChat(sample.Goal, files, null);
        var setup = mode == ROUTED_MODE ? new WorkSetup { Files = paths, Adaptive = true }
            : new WorkSetup { Files = paths, Validate = true, Parallel = mode == PARALLEL };
        var timer = Stopwatch.StartNew();
        RunResult? run = null;
        WorkItem? job = null;
        string? failure = null;
        EvidenceRejection? rejection = null;
        RunUsage? usage = null;
        try
        {
            if (mode == SINGLE)
            {
                run = await runner.RunAsync(task, default);
            }
            else
            {
                job = await engine.CreateAsync(name, sample.Goal, setup, null, default);
            }
        }
        catch (Exception ex)
        {
            failure = ex.GetType().Name;
            rejection = EvidenceRejection.From(ex);
            usage = ex.Data[typeof(RunUsage)] as RunUsage;
            job = services.GetRequiredService<IWorkStore>().List().SingleOrDefault();
        }
        timer.Stop();
        var row = Score(sample, mode, run, job, meter, timer.ElapsedMilliseconds, failure, rejection, usage);
        meter.Trace?.Complete(store, new
        {
            failure,
            reason = rejection?.Code,
            answer = run?.Answer,
            usage = run?.Tokens,
            tools = run?.Executions.Select(e => new { e.Call.Name, e.Call.Arguments, e.Output, e.Error }),
            state = job is null ? null : new
            {
                job.State,
                job.Error,
                job.Steps,
                job.Results,
                job.Evidence,
                job.PendingDraft,
                job.Buffered,
                job.Repairs,
                job.Rejections,
                job.Requests,
                job.Tools,
                job.Tokens,
                job.MissingUsage
            },
            decision = new { sample.Id, mode, meter.Calls }
        }, rescore && mode == SINGLE && run is not null
            && sample.Correct(run.Answer) && sample.Located(run.Answer, run, null)
            && sample.CalculatorVerified(run, null) is not false,
            verifiedReread: run?.Executions.Any(read => read.Checkpoint is
            {
                Verified: false,
                Marker: not null
            }) == true);
        if (meter.Trace is { Recording: true })
        {
            RoundJournal.Save(store, row);
        }
        report.WriteLine(row);
        Console.Error.WriteLine(row);
        if (meter.Fatal || failure != null && meter.Calls == 0)
        {
            throw new InvalidOperationException("Run interrupted. Inspect the partial report.");
        }
    }

    private static string Score(Case sample, string mode, RunResult? run, WorkItem? job, Meter meter,
        long elapsed, string? failure, EvidenceRejection? rejection, RunUsage? usage)
    {
        bool completed = failure is null && (run is not null || job?.State == WorkState.Completed);
        string answer = completed ? run?.Answer ?? job!.Results[^1] : string.Empty;
        long? tokens = run?.Tokens ?? job?.Tokens ?? usage?.Tokens ?? rejection?.Tokens;
        bool missing = (run?.Turns ?? job?.Requests ?? usage?.Turns ?? rejection?.Turns) != meter.Calls
            || tokens is null || job is not null && (job.MissingUsage || job.Timeline.Any(r => r.Total is null));
        return JsonSerializer.Serialize(new
        {
            sample.Id,
            Mode = mode,
            Composition.MODEL,
            Composition.LIMIT,
            meter.Calls,
            meter.Overlap,
            InitialStrategy = job?.Route is { } route ? StrategyName(route.FallbackFrom ?? route.Strategy) : null,
            FinalStrategy = job?.Route is { } final ? StrategyName(final.Strategy) : null,
            Fallback = job?.Route?.FallbackFrom is not null,
            RouteReason = job?.Route?.Reason,
            Milliseconds = elapsed,
            Tokens = tokens,
            MissingUsage = missing,
            Status = failure ?? job?.State.ToString() ?? "Completed",
            Answer = answer,
            Correct = completed && sample.Correct(answer),
            Located = completed && sample.Located(answer, run, job),
            CorrectedLocally = run is not null && run.Answer != run.ResearchAnswer && run.Reviews.IsEmpty,
            RenderedLocally = job?.Evidence.Any(step => step.RenderedLocally) ?? false,
            BoundOperands = job?.Evidence.Count(step => step.Operand is not null) ?? 0,
            RecoveredReads = job?.Evidence.Count(step => !step.RenderedLocally && step.RecoveredRows
                && !step.Facts.IsEmpty) ?? 0,
            RecoveredRows = job?.Evidence.Any(step => step.RecoveredRows) ?? false,
            CalculatorVerified = sample.CalculatorVerified(run, job),
            Rejected = job?.Rejections ?? 0,
            Repairs = job?.Repairs ?? 0,
            Graph = job?.Graph,
            PlanIssues = job?.Timeline.Where(r => r.PlanIssue != null).Select(r => new { r.Number, r.PlanIssue }),
            Reason = rejection?.Code ?? job?.Error,
            Failure = job?.Failure
        });
    }

    private static void CheckKey(Case sample)
    {
        (string?, string)[] readings = [(sample.WestName, sample.West), (sample.EastName, sample.East)];
        string key = $"Result: {sample.Expected}\n{sample.WestLine}\n{sample.EastLine}";
        if (!sample.Correct(key) || !sample.Located(key, readings)
            || sample.Correct(key.Replace(sample.Expected, "wrong", StringComparison.Ordinal))
            || sample.Located(key, [(sample.WestName, sample.East), (sample.EastName, sample.West)])
            || sample.Located(key, []) || sample.Located(key.Replace(sample.EastLine, "wrong"), readings))
        {
            throw new InvalidDataException(sample.Id);
        }
    }

    private static async Task CheckLimitAsync(HttpClient client, Meter meter)
    {
        for (int attempt = 0; attempt <= Composition.LIMIT; attempt++)
        {
            try
            {
                using var response = await client.PostAsync(Meter.Endpoint, null);
            }
            catch (InvalidOperationException) when (attempt == Composition.LIMIT && meter.Calls == Composition.LIMIT)
            {
                return;
            }
        }
        throw new InvalidOperationException("Failed to enforce the per-attempt limit.");
    }

    private static async Task CheckCeilingAsync(int total, int ceiling)
    {
        using var meter = new Meter(false, ceiling);
        using var client = new HttpClient(meter, disposeHandler: false);
        try
        {
            using var response = await client.PostAsync(Meter.Endpoint, null);
        }
        catch (InvalidOperationException) when (total == ceiling && meter.Calls == 0)
        {
            return;
        }
        throw new InvalidOperationException("The offline run must exercise the entire shared allowance.");
    }

    private const string RESCORE = "--rescore";
    private const string REPLAY = "--replay";
    private const string RESUME = "--resume";
    private const string RECORD = "--record";
    private const string SINGLE = "single";
    private const string SEQUENTIAL = "sequential";
    private const string PARALLEL = "parallel";
    private const string CHECK = "--check";
    private const string RC2 = "--rc2";
    private const string RC = "--rc";
    private const string INDEPENDENT = "--independent";
    private const string ROUTED = "--routed";
    private const string ROUTED_MODE = "routed";
    private const string QUALIFICATION = "--qualification";
    private const string STABILITY = "--stability";
    private const string EVIDENCE = "--evidence";
    private const string CANDIDATE = "--candidate";
    private const string ADAPTIVE = "--adaptive";
    private const string RELEASE = "--release";
    private const string MIXED = "--mixed";
    private const string STRUCTURED = "--structured";
    private const string HOLDOUT = "--holdout";
    private const string FRESH = "--fresh";
    private const string LIVE = "--live";
    private static readonly string[] _modes = [SINGLE, SEQUENTIAL, PARALLEL];
}
