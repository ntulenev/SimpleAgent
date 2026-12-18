namespace SimpleAgent.Logic;

/// <summary>Limits the number of model requests in one run.</summary>
public sealed class RunOptions
{
    /// <summary>Selects one trusted skill explicitly for this invocation.</summary>
    /// <param name="directory">The directory containing the requested SKILL.md.</param>
    public void SelectSkill(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        SkillDirectory = Path.GetFullPath(directory);
    }

    /// <summary>Gets the requested skill directory, independent of host configuration binding.</summary>
    public string? SkillDirectory { get; private set; }

    /// <summary>Gets restrictions shared by research, evaluation and desktop runs.</summary>
    public AgentPolicies AgentPolicies { get; init; } = new();

    /// <summary>Gets or sets whether to require a verified research workflow.</summary>
    public bool UseWorkflow { get; set; }

    /// <summary>Gets the maximum number of model turns.</summary>
    public int MaxTurns { get; init; } = DEFAULT_TURNS;

    /// <summary>Gets whether the configured budget is within the supported range.</summary>
    public bool IsValid => MaxTurns is >= 1 and <= MAX_TURNS && MaxTokens is null or > 0
        && MaxExternalTools is null or > 0 && PlanContextTokens >= MIN_PLAN_CONTEXT
        && AutoCompactPercent is >= 0 and <= FULL_PERCENT
        && AgentPolicies is { IsValid: true };

    /// <summary>Gets the optional number of external functions to offer on each model turn.</summary>
    public int? MaxExternalTools { get; init; }

    /// <summary>Gets the planning harness context window, including its response reserve.</summary>
    public int PlanContextTokens { get; init; } = DEFAULT_PLAN_CONTEXT;

    /// <summary>Gets the explicit research window for local previews before a provider is started.</summary>
    public int? ResearchContextTokens { get; init; }

    /// <summary>Gets the SealBot compaction threshold as a percentage, or zero to disable it.</summary>
    public int AutoCompactPercent { get; init; } = DEFAULT_COMPACT_PERCENT;

    /// <summary>Gets the optional total usage limit checked between requests.</summary>
    public long? MaxTokens { get; init; }

    /// <summary>The largest supported turn budget.</summary>
    public const int MAX_TURNS = 20;
    internal const int PLAN_OUTPUT_TOKENS = 4_096;
    private const int MIN_PLAN_CONTEXT = 2 * PLAN_OUTPUT_TOKENS;
    private const int DEFAULT_PLAN_CONTEXT = 32_768;
    private const int DEFAULT_COMPACT_PERCENT = 80;
    private const int FULL_PERCENT = 100;
    private const int DEFAULT_TURNS = 6;
}
