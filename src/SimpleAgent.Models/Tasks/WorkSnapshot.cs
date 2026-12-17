using System.Collections.Immutable;

namespace SimpleAgent.Hosting;

/// <summary>Immutable plan, execution state and accumulated charges shared by task workflows.</summary>
public abstract record WorkSnapshot
{
    /// <summary>Gets the template that scheduled this independent run.</summary>
    public string? ScheduledBy { get; init; }
    /// <summary>Gets the unique local task name.</summary>
    public required string Name { get; init; }
    /// <summary>Gets the original user goal.</summary>
    public required string Goal { get; init; }
    /// <summary>Gets whether the user authorized web research.</summary>
    public bool Web { get; init; }
    /// <summary>Gets whether each step uses the evidence workflow.</summary>
    public bool UseWorkflow { get; init; }
    /// <summary>Gets the selected model ID.</summary>
    public required string Model { get; init; }
    /// <summary>Gets the provider address for validation on resume.</summary>
    public required string Provider { get; init; }
    /// <summary>Gets the verified Codex owner hash. Older tasks have no verified owner.</summary>
    public string? AccountId { get; init; }
    /// <summary>Gets the number of trailing attachments selected for knowledge retrieval.</summary>
    public int KnowledgeCount { get; init; }
    /// <summary>Gets the resolved instruction snapshot for this task only.</summary>
    public string? Skill { get; init; }
    /// <summary>Gets relevant notes explicitly copied into the task on creation.</summary>
    public ImmutableArray<string> Notes { get; init; } = [];
    /// <summary>Gets the fingerprint of explicitly enabled MCP settings, without their credentials.</summary>
    public string? ConnectorId { get; init; }
    /// <summary>Gets whether planning must stop for review before executing a worker.</summary>
    public bool ReviewPlan { get; init; }
    /// <summary>Gets whether pending steps use the exact fact ordinals chosen by a manual editor.</summary>
    public bool FixedOperands { get; init; }
    /// <summary>Gets whether each step requires matched evidence and a complete response.</summary>
    public bool Validate { get; init; }
    /// <summary>Gets the total number of validation failures across attempts.</summary>
    public int Rejections { get; init; }
    /// <summary>Gets the number of automatic corrections attempted across all steps.</summary>
    public int Repairs { get; init; }
    /// <summary>Gets the number of revised plans generated after the original plan.</summary>
    public int Replans { get; init; }

    /// <summary>Gets whether the plan can contain independent groups.</summary>
    public bool Parallel { get; init; }
    /// <summary>Gets the ordered plan.</summary>
    public ImmutableArray<string> Steps { get; init; } = [];
    /// <summary>Gets the committed step results.</summary>
    public ImmutableArray<string> Results { get; init; } = [];
    /// <summary>Gets the current lifecycle state.</summary>
    public WorkState State { get; init; }
    /// <summary>Gets a short failure category when applicable.</summary>
    public string? Error { get; init; }
    /// <summary>Gets the number of started model calls.</summary>
    public int Requests { get; init; }
    /// <summary>Gets the number of reported tokens.</summary>
    public long Tokens { get; init; }
    /// <summary>Gets the number of tool attempts.</summary>
    public int Tools { get; init; }
    /// <summary>Gets per-request measurements, excluding task content and local identifiers.</summary>
    public ImmutableArray<WorkRequest> Timeline { get; init; } = [];
    /// <summary>Gets whether a completed response lacked mandatory usage.</summary>
    public bool MissingUsage { get; init; }
    /// <summary>Gets the cumulative active duration.</summary>
    public TimeSpan Elapsed { get; init; }
    /// <summary>Gets the committed revision for conditional edits. Legacy snapshots start at zero.</summary>
    public long Revision { get; init; }
    /// <summary>Gets the last update in UTC.</summary>
    public DateTimeOffset Updated { get; init; }
    internal bool IsActive => State is WorkState.Running or WorkState.Planning or WorkState.Pausing;
}
