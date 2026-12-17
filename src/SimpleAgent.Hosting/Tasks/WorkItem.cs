using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace SimpleAgent.Hosting;

/// <summary>Immutable task snapshot. Results form a completed prefix of the plan.</summary>
public sealed record WorkItem
{
    /// <summary>Exports to a new Markdown file with the standalone exporter.</summary>
    /// <param name="destination">The new file path chosen by the user.</param>
    public void Export(string destination) => WorkResultExporterFactory.Create().Export(this, destination);

    internal string FinalResult => State == WorkState.Completed && !Results.IsEmpty ? Results[^1]
        : throw new InvalidOperationException("Complete the task before exporting.");

    internal void RequireCurrent(WorkItem? expected)
    {
        if (expected is not null && (Name != expected.Name || Revision != expected.Revision
            || Updated != expected.Updated))
        {
            throw new InvalidOperationException("The plan changed. Refresh the task before continuing.");
        }
    }

    internal static void ValidateName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!MemoryOptions.IsProfileName(name))
        {
            throw new ArgumentException("Use 1–64 ASCII letters, digits, hyphens or underscores for the task name.");
        }
    }

    internal static void ValidateResources(string goal, IReadOnlyList<string> files)
    {
        if (goal.Length > MAX_GOAL_LENGTH || files.Count > MAX_FILES
            || files.DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).Count() != files.Count)
        {
            throw new ArgumentException(
                $"Use up to {MAX_FILES} distinct filenames and a goal of up to {MAX_GOAL_LENGTH} characters.");
        }
    }

    internal static void ValidateSteps(ImmutableArray<string> steps)
    {
        if (steps.IsDefaultOrEmpty || steps.Length > MAX_STEPS
            || steps.Any(step => string.IsNullOrWhiteSpace(step) || step.Length > MAX_STEP_LENGTH))
        {
            throw new ArgumentException($"A plan needs 1–{MAX_STEPS} steps of up to {MAX_STEP_LENGTH} characters.");
        }
    }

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
    internal WorkBudget Budget => new(Limits.MaxRequests, Requests,
        Math.Min(Limits.MaxTokens, Policy?.MaxTokens ?? Limits.MaxTokens), Tokens,
        WorkBudget.ToolLimit(Limits.MaxTools, Policy?.Permissions.MaxToolCalls), Tools);

    [JsonInclude]
    internal int SchemaVersion { get; init; }

    [JsonInclude]
    internal int PriorRequests { get; init; }

    [JsonInclude]
    internal long PriorTokens { get; init; }

    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    internal bool RequiresTurnReview { get; init; }

    [JsonInclude]
    internal WorkExecutionPolicy? Policy { get; init; }
    /// <summary>Gets the lifetime budget chosen at creation.</summary>
    public required WorkOptions Limits { get; init; }
    /// <summary>Gets the approved source files.</summary>
    public ImmutableArray<WorkFile> Files { get; init; } = [];
    /// <summary>Gets the number of trailing attachments selected for knowledge retrieval.</summary>
    public int KnowledgeCount { get; init; }
    /// <summary>Gets the resolved instruction snapshot for this task only.</summary>
    public string? Skill { get; init; }
    /// <summary>Gets relevant notes explicitly copied into the task on creation.</summary>
    public ImmutableArray<string> Notes { get; init; } = [];
    /// <summary>Gets the fingerprint of explicitly enabled MCP settings, without their credentials.</summary>
    public string? ConnectorId { get; init; }
    [JsonInclude]
    internal Guid Attempt { get; init; }

    /// <summary>Gets a single pending operation for an active executor.</summary>
    [JsonConverter(typeof(WorkApprovalConverter))]
    public WorkApproval? Approval { get; init; }
    /// <summary>Gets whether this reviewed template is eligible for a new schedule.</summary>
    [JsonIgnore]
    public bool CanSchedule => State == WorkState.Paused && !ReviewPlan && !Steps.IsEmpty && Results.IsEmpty
        && Buffered.IsEmpty && PendingDraft is null && ScheduledBy is null && !MissingUsage && Approval is null
        && !RequiresTurnReview && Policy is not null
        && (Provider != ProviderIdentity.CODEX || !string.IsNullOrWhiteSpace(AccountId));

    /// <summary>Gets whether planning must stop for review before executing a worker.</summary>
    public bool ReviewPlan { get; init; }
    /// <summary>Gets whether pending steps use the exact fact ordinals chosen by a manual editor.</summary>
    public bool FixedOperands { get; init; }
    /// <summary>Gets the saved adaptive decision, or null for a manually configured task.</summary>
    public WorkRoute? Route { get; init; }
    /// <summary>Gets whether each step requires matched evidence and a complete response.</summary>
    public bool Validate { get; init; }
    /// <summary>Gets the rejected draft of the pending step, separate from approved history.</summary>
    public WorkDraft? PendingDraft { get; init; }
    /// <summary>Gets explicit user decisions in chronological order.</summary>
    public ImmutableArray<WorkReply> Replies { get; init; } = [];
    /// <summary>Gets a single set of questions awaiting an answer.</summary>
    [JsonIgnore]
    public string? Question => State == WorkState.WaitingForInput && PendingDraft is { } draft
        ? string.Join(Environment.NewLine, draft.Evidence.Questions) : null;

    /// <summary>Gets the total number of validation failures across attempts.</summary>
    public int Rejections { get; init; }
    /// <summary>Gets the number of automatic corrections attempted across all steps.</summary>
    public int Repairs { get; init; }
    /// <summary>Gets the number of revised plans generated after the original plan.</summary>
    public int Replans { get; init; }

    /// <summary>Gets whether the plan can contain independent groups.</summary>
    public bool Parallel { get; init; }
    /// <summary>Gets independently finished steps awaiting ordered publication.</summary>
    public ImmutableArray<WorkDraft> Buffered { get; init; } = [];

    /// <summary>Gets the dependency stages of the current plan in order.</summary>
    [JsonIgnore]
    public string Graph => string.Concat(Steps.Select((step, index) =>
        (index == 0 ? string.Empty : Parallel && WorkGraph.Concurrent(step) ? " + " : " → ")
        + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>Gets the ordered plan.</summary>
    public ImmutableArray<string> Steps { get; init; } = [];
    /// <summary>Gets the committed step results.</summary>
    public ImmutableArray<string> Results { get; init; } = [];
    /// <summary>Gets the measured evidence for steps created with structured task support.</summary>
    public ImmutableArray<WorkEvidence> Evidence { get; init; } = [];

    internal object History() => Steps.Zip(Results, (step, result) => new { step, result })
        .Select((entry, index) => new
        {
            entry.step,
            entry.result,
            findings = Evidence.FirstOrDefault(evidence => evidence.Step == index + 1)
        });

    /// <summary>Gets the current lifecycle state.</summary>
    public WorkState State { get; init; }
    /// <summary>Gets a short failure category when applicable.</summary>
    public string? Error { get; init; }
    /// <summary>Gets the content-free failure location, cleared when a new attempt starts.</summary>
    public WorkFailure? Failure { get; init; }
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
    /// <summary>Gets the total token cost estimate only if every attempted request can be priced.</summary>
    [JsonIgnore]
    public decimal? EstimatedUsd => Timeline.Length == Requests && Requests > 0
        && Timeline.All(entry => entry.EstimatedUsd.HasValue) ? Timeline.Sum(entry => entry.EstimatedUsd) : null;

    /// <summary>Gets the cumulative active duration.</summary>
    public TimeSpan Elapsed { get; init; }
    /// <summary>Gets the committed revision for conditional edits. Legacy snapshots start at zero.</summary>
    public long Revision { get; init; }
    /// <summary>Gets the last update in UTC.</summary>
    public DateTimeOffset Updated { get; init; }
    /// <summary>Gets whether an executor owns or last owned this task.</summary>
    [JsonIgnore]
    public bool Active => State is WorkState.Running or WorkState.Planning or WorkState.Pausing;

    /// <summary>Gets whether this task was recovered after its executor stopped.</summary>
    [JsonIgnore]
    public bool Interrupted => State == WorkState.Paused && (Failure?.Code == WorkFailureCodes.INTERRUPTED
        || Failure is null && Error == LEGACY_INTERRUPTION);

    internal const string LEGACY_INTERRUPTION = "Interrupted";
    internal const int MAX_FILES = 8;
    internal const int MAX_RESULT = 16_000;
    internal const int MAX_STEPS = 8;
    internal const int MAX_STEP_LENGTH = 600;
    internal const int MAX_GOAL_LENGTH = 4_000;
}
