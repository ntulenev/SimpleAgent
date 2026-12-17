namespace SimpleAgent.Hosting;

/// <summary>Limits shared across planning, all steps and retries of a saved task.</summary>
public sealed class WorkOptions
{
    /// <summary>Gets the maximum worker request reservation per UTC day.</summary>
    public int DailyRequests { get; init; } = DAILY_REQUESTS;
    /// <summary>Gets the maximum worker request reservation per UTC month.</summary>
    public int MonthlyRequests { get; init; } = MONTHLY_REQUESTS;
    /// <summary>Gets the number of concurrent workers per independent group.</summary>
    public int MaxParallelism { get; init; } = DEFAULT_PARALLELISM;
    /// <summary>Gets the maximum number of model requests started across all steps.</summary>
    public int MaxRequests { get; init; } = DEFAULT_REQUESTS;
    /// <summary>Gets the cumulative reported token limit checked before another request.</summary>
    public long MaxTokens { get; init; } = DEFAULT_TOKENS;
    /// <summary>Gets the combined hosted and local tool allowance.</summary>
    public int MaxTools { get; init; } = DEFAULT_TOOLS;
    /// <summary>Gets the maximum active execution time across attempts.</summary>
    public int MaxMinutes { get; init; } = DEFAULT_MINUTES;

    /// <summary>Gets the optional price in USD per million input tokens for this model.</summary>
    public decimal? InputUsdPerMillion { get; init; }
    /// <summary>Gets the optional price in USD per million output tokens for this model.</summary>
    public decimal? OutputUsdPerMillion { get; init; }

    internal WorkOptions Restrict(WorkOptions host) => new()
    {
        MaxParallelism = Math.Min(MaxParallelism, host.MaxParallelism),
        MaxRequests = Math.Min(MaxRequests, host.MaxRequests),
        MaxTokens = Math.Min(MaxTokens, host.MaxTokens),
        MaxTools = Math.Min(MaxTools, host.MaxTools),
        MaxMinutes = Math.Min(MaxMinutes, host.MaxMinutes),
        DailyRequests = host.DailyRequests,
        MonthlyRequests = host.MonthlyRequests,
        InputUsdPerMillion = InputUsdPerMillion,
        OutputUsdPerMillion = OutputUsdPerMillion
    };

    internal decimal? Estimate(long? input, long? output, long? total)
    {
        if (input is not >= 0 || output is not >= 0 || total is not >= 0
            || input > total || total - input != output)
        {
            return null;
        }
        return (input * InputUsdPerMillion + output * OutputUsdPerMillion) / MILLION;
    }

    internal string Root { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SimpleAgent", "tasks");
    internal bool IsValid => DailyRequests > 0 && MonthlyRequests > 0
        && MaxParallelism is > 0 and <= WorkItem.MAX_STEPS && MaxRequests > 0 && MaxTokens > 0
        && MaxTools > 0 && MaxMinutes is > 0 and <= DAY_MINUTES
        && ((InputUsdPerMillion is null && OutputUsdPerMillion is null)
            || (InputUsdPerMillion is >= 0 and <= MILLION && OutputUsdPerMillion is >= 0 and <= MILLION));
    private const decimal MILLION = 1_000_000m;
    private const int DAILY_REQUESTS = 100;
    private const int MONTHLY_REQUESTS = 1_000;
    private const int DEFAULT_PARALLELISM = 3;
    private const int DEFAULT_REQUESTS = 24;
    private const int DEFAULT_TOKENS = 100_000;
    private const int DEFAULT_TOOLS = 48;
    private const int DEFAULT_MINUTES = 20;
    private const int DAY_MINUTES = 24 * 60;
}
