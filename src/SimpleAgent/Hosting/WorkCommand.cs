using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Terminal;

namespace SimpleAgent.Hosting;

/// <summary>Parses and executes the explicit task management commands.</summary>
/// <param name="Action">The requested operation.</param>
/// <param name="Name">The local task name or an empty string for listing.</param>
/// <param name="Values">Goal, pending steps or export destination.</param>
internal sealed record WorkCommand(string Action, string Name, string[] Values)
{
    internal static WorkCommand Parse(string[] args)
    {
        if (args is ["worker"] or ["schedules"])
        {
            return new(args[0], string.Empty, []);
        }
        if (args is ["list"])
        {
            return new("list", string.Empty, []);
        }
        if (args is not [var action, var name, .. var values] || !MemoryOptions.IsProfileName(name))
        {
            throw new ArgumentException(USAGE);
        }
        if (action == "start" && values.Length > 0 && !values[^1].StartsWith("--", StringComparison.Ordinal))
        {
            List<string> files = [];
            List<string> knowledge = [];
            string? skill = null;
            string? profile = null;
            bool web = false;
            bool parallel = false;
            bool mcp = false;
            bool planOnly = false;
            bool adaptive = false;
            bool validate = false;
            for (int i = 0; i < values.Length - 1; i++)
            {
                switch (values[i])
                {
                    case "--adaptive" when !adaptive: adaptive = true; break;
                    case "--validate" when !validate: validate = true; break;
                    case "--knowledge" when i + 1 < values.Length - 1: knowledge.Add(values[++i]); break;
                    case "--skill" when skill is null && i + 1 < values.Length - 1: skill = values[++i]; break;
                    case "--profile" when profile is null && i + 1 < values.Length - 1: profile = values[++i]; break;
                    case "--mcp" when !mcp: mcp = true; break;
                    case "--parallel" when !parallel: parallel = true; break;
                    case "--web" when !web: web = true; break;
                    case "--plan-only" when !planOnly: planOnly = true; break;
                    case "--file" when i + 1 < values.Length - 1: files.Add(values[++i]); break;
                    default: throw new ArgumentException(USAGE);
                }
            }
            if (adaptive && (web || mcp || parallel || validate || profile is not null || skill is not null
                || knowledge.Count > 0))
            {
                throw new ArgumentException("Combine --adaptive only with --file and --plan-only.");
            }
            return new(action, name, [values[^1]])
            {
                Setup = new WorkSetup
                {
                    Adaptive = adaptive,
                    Files = [.. files],
                    Knowledge = [.. knowledge],
                    Skill = skill,
                    Profile = profile,
                    Web = web,
                    PlanOnly = planOnly,
                    Validate = validate,
                    Mcp = mcp,
                    Parallel = parallel
                }
            };
        }
        return (action, values.Length) switch
        {
            (BIND_ACCOUNT, 1) when values[0] == "--confirm" => new(action, name, values),
            ("schedule", SCHEDULE_ARGUMENTS) or ("unschedule", 0) => new(action, name, values),
            ("show" or "evidence" or "stats" or "pause" or "cancel" or "resume" or "retry" or "replan",
                0) or ("edit", > 0) or ("export" or "answer" or "approve" or "deny", 1)
                => new(action, name, values),
            _ => throw new ArgumentException(USAGE)
        };
    }

    internal async Task<WorkState?> ExecuteAsync(IServiceProvider services, CancellationToken token)
    {
        var store = services.GetRequiredService<IWorkStore>();
        if (Action == "worker")
        {
            Console.WriteLine("Watching scheduled tasks. Press Ctrl+C to stop.");
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return null;
            }
        }
        if (Action is "schedules" or "schedule" or "unschedule")
        {
            if (Action == "schedule")
            {
                var culture = System.Globalization.CultureInfo.InvariantCulture;
                var due = DateTimeOffset.ParseExact(Values[0], UTC_FORMAT, culture,
                    System.Globalization.DateTimeStyles.AssumeUniversal);
                store.Schedule(new WorkSchedule(Name, due, Values[1], int.Parse(Values[PRIORITY_INDEX], culture)));
            }
            else if (Action == "unschedule")
            {
                store.Unschedule(Name);
            }
            var schedules = store.InspectSchedules();
            foreach (var name in schedules.Unreadable)
            {
                Console.Error.WriteLine(RunTrace.Clean($"Unreadable schedule: {name}"));
            }
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(schedules.Items));
            return null;
        }
        if (Action == "list")
        {
            var listing = store.Inspect();
            foreach (var name in listing.Unreadable)
            {
                Console.Error.WriteLine(RunTrace.Clean($"Unreadable saved task: {name}"));
            }
            foreach (var task in listing.Items)
            {
                Print(task);
            }
            return null;
        }
        var engine = Live ? services.GetRequiredService<IWorkEngine>() : null;
        int completed = -1;
        void Observe(WorkItem snapshot)
        {
            if (snapshot.Approval is { Granted: null } request)
            {
                Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(request));
            }
            if (completed != snapshot.Results.Length)
            {
                completed = snapshot.Results.Length;
                Print(snapshot);
            }
        }
        var item = Action switch
        {
            BIND_ACCOUNT => await engine!.BindAccountAsync(Name, token),
            "start" => await engine!.CreateAsync(Name, Values.Single(), Setup, Observe, token),
            "resume" or "retry" => await engine!.ContinueAsync(Name, Action == "retry", Observe, token),
            "replan" => await engine!.ReplanAsync(Name, Observe, token),
            "approve" or "deny" => store.Decide(Name, Guid.Parse(Values.Single()), Action == "approve"),
            "answer" => store.Answer(store.Get(Name), Values.Single()),
            "edit" => store.Edit(Name, Values),
            "pause" => store.Pause(Name),
            "cancel" => store.Cancel(Name),
            _ => store.Get(Name)
        };
        if (Action == "evidence")
        {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(item.Evidence));
            return item.State;
        }
        if (Action == "stats")
        {
            Console.WriteLine(Statistics(item));
            return item.State;
        }
        if (Action == "export")
        {
            services.GetRequiredService<IWorkResultExporter>().Export(item, Values.Single());
        }
        Print(item);
        Console.WriteLine(RunTrace.Clean(item.Goal));
        if (item.Route is { } route)
        {
            Console.WriteLine($"Adaptive · {route.Label} · {route.Reason}");
        }
        if (item.Parallel)
        {
            Console.WriteLine(item.Graph);
        }
        if (item.Approval is { } approval)
        {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(approval));
        }
        if (item.Question is { } question)
        {
            Console.WriteLine(RunTrace.Clean($"Input requested by the model · {question}"));
            Console.WriteLine("Use task answer NAME TEXT, then task resume NAME. Do not share secrets.");
        }
        else if (item.PendingDraft is { } draft)
        {
            Console.WriteLine(RunTrace.Clean($"Pending review · {draft.Reason}\n{draft.Answer}"));
        }
        for (int index = 0; index < item.Steps.Length; index++)
        {
            Console.WriteLine(RunTrace.Clean($"{index + 1}. {item.Steps[index]}"));
            if (index < item.Results.Length)
            {
                Console.WriteLine(RunTrace.Clean(item.Results[index]));
            }
        }
        return item.State;
    }

    internal static string Statistics(WorkItem item) => System.Text.Json.JsonSerializer.Serialize(new
    {
        state = item.State.ToString(),
        failure = item.Failure,
        strategy = item.Route?.Strategy.ToString(),
        route_reason = item.Route?.Reason,
        validated_mode = item.Validate,
        rejections = item.Rejections,
        repairs = item.Repairs,
        replans = item.Replans,
        completed = item.Results.Length,
        steps = item.Steps.Length,
        requests = item.Requests,
        elapsed_ms = item.Elapsed.TotalMilliseconds,
        tokens = item.Tokens,
        missing_usage = item.MissingUsage,
        recorded_requests = item.Timeline.Length,
        tools = item.Tools,
        estimated_usd = item.EstimatedUsd,
        timeline = item.Timeline.Select(request => new
        {
            plan_issue = request.PlanIssue,
            number = request.Number,
            phase = request.Reviewing ? "review" : request.Planning ? "planning" : "step",
            step = request.Step,
            duration_ms = request.Duration?.TotalMilliseconds,
            input = request.Input,
            output = request.Output,
            total = request.Total,
            tools = request.Tools,
            tool_errors = request.ToolErrors,
            estimated_usd = request.EstimatedUsd
        })
    });

    private static void Print(WorkItem item) => Console.WriteLine(RunTrace.Clean(
        $"{item.Name} · {item.State} · {item.Results.Length}/{item.Steps.Length} steps · " +
        $"{item.Requests} requests · {item.Tools} tools · {item.Tokens} tokens · {item.Error}"));

    internal bool Live => Action is BIND_ACCOUNT or "worker" or "start" or "resume" or "retry" or "replan";
    private WorkSetup Setup { get; init; } = new();
    private const string BIND_ACCOUNT = "bind-account";
    private const int SCHEDULE_ARGUMENTS = 3;
    private const int PRIORITY_INDEX = SCHEDULE_ARGUMENTS - 1;
    private const string UTC_FORMAT = "yyyy-MM-dd'T'HH:mm'Z'";
    private const string USAGE =
        "Use task start NAME [--adaptive] [--web] [--file path] [--plan-only] GOAL or task list. See --help.";
}
