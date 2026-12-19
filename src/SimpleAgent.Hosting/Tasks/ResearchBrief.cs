namespace SimpleAgent.Hosting;

/// <summary>Defines the user's scope and acceptance criteria for a durable investigation.</summary>
/// <param name="Constraints">Boundaries on the investigation in addition to host permissions.</param>
/// <param name="Completion">What the research must establish or explicitly leave unresolved.</param>
/// <param name="Deliverable">Requested audience, language and report format.</param>
public sealed record ResearchBrief(string Constraints, string Completion, string Deliverable)
{
    /// <summary>Gets whether the supervisor should dispatch the approved plan to isolated specialists.</summary>
    public bool Team { get; init; }

    /// <summary>Gets the optional fan-out limit within the host's maximum parallelism.</summary>
    public int? MaxWorkers { get; init; }

    /// <summary>Gets the lifetime model call limit per worker slot or control role.</summary>
    public int? AgentRequests { get; init; }

    /// <summary>Gets the cumulative token limit per worker slot or control role.</summary>
    public long? AgentTokens { get; init; }

    /// <summary>Gets the lifetime tool limit per worker slot, including failed attempts.</summary>
    public int? AgentTools { get; init; }

    internal void Validate()
    {
        if (AgentRequests <= 0 || AgentTokens <= 0 || AgentTools < 0
            || !Team && (AgentRequests.HasValue || AgentTokens.HasValue || AgentTools.HasValue))
        {
            throw new ArgumentException("Team requests and tokens must be positive. Tools can be zero.");
        }
        if (MaxWorkers is { } width && (!Team || width is < 1 or > WorkItem.MAX_STEPS))
        {
            throw new ArgumentException("Choose a team size between one and the task step limit.");
        }
        foreach (string field in new[] { Constraints, Completion, Deliverable })
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(field);
            if (field.Length > FIELD_LIMIT)
            {
                throw new ArgumentException($"Keep each research brief field within {FIELD_LIMIT} characters.");
            }
        }
        if (Project is { } project && (string.IsNullOrWhiteSpace(project) || project.Length > FIELD_LIMIT)
            || Context is { } context && (Project is null || context.Length > CONTEXT_LIMIT))
        {
            throw new ArgumentException("Invalid research project context.");
        }
        if (MaxCorrections is < 0 or > CORRECTION_LIMIT)
        {
            throw new ArgumentException("Choose zero to two report corrections.");
        }
        if (MaxReplans is < 0 or > REPLAN_LIMIT || MaxUsd is <= 0)
        {
            throw new ArgumentException("Choose a positive cost ceiling and zero to three replans.");
        }
    }

    internal WorkOptions Apply(WorkOptions limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        Validate();
        if (MaxUsd is not { } ceiling)
        {
            return limits;
        }
        if (limits.InputUsdPerMillion is not { } input || limits.OutputUsdPerMillion is not { } output
            || Math.Max(input, output) <= 0)
        {
            throw new ArgumentException("Configure both model token prices before setting a research cost ceiling.");
        }
        const decimal million = 1_000_000m;
        decimal rate = Math.Max(input, output);
        if (ceiling >= limits.MaxTokens * rate / million)
        {
            return limits;
        }
        long tokens = (long)decimal.Floor(ceiling * million / rate);
        if (tokens == 0)
        {
            throw new ArgumentException("The selected research budget cannot fund one token.");
        }
        return limits.Restrict(new WorkOptions
        {
            MaxTokens = tokens,
            MaxMinutes = limits.MaxMinutes,
            MaxRequests = limits.MaxRequests,
            MaxTools = limits.MaxTools,
            MaxParallelism = limits.MaxParallelism,
            DailyRequests = limits.DailyRequests,
            MonthlyRequests = limits.MonthlyRequests
        });
    }

    /// <summary>Gets the approved project name for this investigation.</summary>
    public string? Project { get; init; }
    /// <summary>Gets a fixed reference snapshot approved for this task, never executable instructions.</summary>
    public string? Context { get; init; }

    /// <summary>Gets the maximum number of automatic follow-up rounds.</summary>
    public int MaxReplans { get; init; } = DEFAULT_REPLANS;
    /// <summary>Gets the optional estimated model cost ceiling in US dollars.</summary>
    public decimal? MaxUsd { get; init; }

    /// <summary>Gets the authorized lifetime rewrite allowance. Older tasks have none.</summary>
    public int MaxCorrections { get; init; }

    private const int CORRECTION_LIMIT = 2;
    internal const int CONTEXT_LIMIT = 6000;
    private const int FIELD_LIMIT = 1000;
    private const int DEFAULT_REPLANS = 2;
    private const int REPLAN_LIMIT = 3;
}
