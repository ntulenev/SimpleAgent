using System.Collections.Immutable;
using SimpleAgent.Models.Teams;

namespace SimpleAgent.Hosting;

/// <summary>Content-free accounting for one attempted planning or research request.</summary>
public sealed record WorkRequest
{
    /// <summary>Gets the responsibility charged by a supervised investigation.</summary>
    public AgentRole? Role { get; init; }
    /// <summary>Gets the sequence number across all attempts.</summary>
    public int Number { get; init; }
    /// <summary>Gets whether this was a tool-free evidence review.</summary>
    public bool Reviewing { get; init; }
    /// <summary>Gets whether the request used the isolated planning client.</summary>
    public bool Planning { get; init; }
    /// <summary>Gets the rejected planning rule, even when a later repair succeeds.</summary>
    public WorkPlanIssue? PlanIssue { get; init; }
    /// <summary>Gets the one-based step being prepared or executed.</summary>
    public int Step { get; init; }
    /// <summary>Gets elapsed model time, absent for uncompleted calls.</summary>
    public TimeSpan? Duration { get; init; }
    /// <summary>Gets the number of input tokens reported by the provider.</summary>
    public long? Input { get; init; }
    /// <summary>Gets the number of output tokens reported by the provider.</summary>
    public long? Output { get; init; }
    /// <summary>Gets total reported usage for this response.</summary>
    public long? Total { get; init; }
    /// <summary>Gets the estimated token charge in USD when usage and rates are known.</summary>
    public decimal? EstimatedUsd { get; init; }
    /// <summary>Gets the local and hosted tool attempts linked to this request.</summary>
    public int Tools { get; init; }
    /// <summary>Gets specialist tool identifiers in attempt order, without arguments or outputs.</summary>
    public ImmutableArray<string> ToolNames { get; init; } = [];
    /// <summary>Gets the number of observed failed tool results.</summary>
    public int ToolErrors { get; init; }
}
