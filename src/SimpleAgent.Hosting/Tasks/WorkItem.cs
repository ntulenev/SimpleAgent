using System.Collections.Immutable;
using System.Text.Json.Serialization;
using SimpleAgent.Models.Teams;

namespace SimpleAgent.Hosting;

/// <summary>Immutable task snapshot. Results form a completed prefix of the plan.</summary>
public sealed record WorkItem : WorkSnapshot
{
    /// <summary>Exports to a new Markdown file with the standalone exporter.</summary>
    /// <param name="destination">The new file path chosen by the user.</param>
    public void Export(string destination) => WorkResultExporterFactory.Create().Export(this, destination);

    internal string FinalResult => State == WorkState.Completed && !Results.IsEmpty
        ? ResearchReport.Render(this)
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

    internal (int Requests, int Tools, long Tokens) Remaining =>
        (Math.Max(0, Budget.Requests), Budget.Tools, Math.Max(0, Budget.Tokens));

    internal WorkBudget Budget => new(Limits.MaxRequests, Requests,
        Math.Min(Limits.MaxTokens, Policy?.MaxTokens ?? Limits.MaxTokens), Tokens,
        WorkBudget.ToolLimit(Limits.MaxTools, Policy?.Permissions.MaxToolCalls), Tools);

    [JsonInclude]
    internal int SchemaVersion { get; init; }

    [JsonInclude]
    internal int PriorRequests { get; init; }

    [JsonInclude]
    internal long PriorTokens { get; init; }

    [JsonInclude]
    internal bool RequiresTurnReview { get; init; }

    [JsonInclude]
    internal WorkExecutionPolicy? Policy { get; init; }
    /// <summary>Gets the optional Deep Research brief for this investigation.</summary>
    public ResearchBrief? Research { get; init; }

    /// <summary>Gets the frozen non-secret provider overrides approved for this team.</summary>
    public ImmutableArray<AgentRoute> AgentRoutes { get; init; } = [];

    /// <summary>Gets the lifetime budget chosen at creation.</summary>
    public required WorkOptions Limits { get; init; }
    /// <summary>Gets the approved source files.</summary>
    public ImmutableArray<WorkFile> Files { get; init; } = [];
    [JsonInclude]
    internal Guid Attempt { get; init; }

    /// <summary>Gets a single pending operation for an active executor.</summary>
    [JsonConverter(typeof(WorkApprovalConverter))]
    public WorkApproval? Approval { get; init; }
    /// <summary>Gets whether this reviewed template is eligible for a new schedule.</summary>
    [JsonIgnore]
    public bool CanSchedule => Research is null && State == WorkState.Paused && !ReviewPlan && !Steps.IsEmpty
        && Results.IsEmpty && Buffered.IsEmpty && PendingDraft is null && ScheduledBy is null && !MissingUsage
        && Approval is null && !RequiresTurnReview && Policy is not null
        && (Provider != ProviderIdentity.CODEX || !string.IsNullOrWhiteSpace(AccountId));

    /// <summary>Gets the saved adaptive decision, or null for a manually configured task.</summary>
    public WorkRoute? Route { get; init; }
    /// <summary>Gets the independent pre-report evidence review, when performed.</summary>
    public ResearchReview? Review { get; init; }

    /// <summary>Gets the lifetime number of automatic report rewrites reserved so far.</summary>
    public int Corrections { get; init; }

    /// <summary>Gets the independent final critique for a published research report.</summary>
    public ResearchReview? Critique { get; init; }

    /// <summary>Gets the rejected draft of the pending step, separate from approved history.</summary>
    public WorkDraft? PendingDraft { get; init; }
    /// <summary>Gets explicit user decisions in chronological order.</summary>
    public ImmutableArray<WorkReply> Replies { get; init; } = [];
    /// <summary>Gets a single set of questions awaiting an answer.</summary>
    [JsonIgnore]
    public string? Question => State == WorkState.WaitingForInput && PendingDraft is { } draft
        ? string.Join(Environment.NewLine, draft.Evidence.Questions) : null;

    /// <summary>Gets independently finished steps awaiting ordered publication.</summary>
    public ImmutableArray<WorkDraft> Buffered { get; init; } = [];

    /// <summary>Gets the reviewed research questions, excluding the final report.</summary>
    [JsonIgnore]
    public ImmutableArray<ResearchQuestion> Questions => ResearchQuestion.From(this);

    /// <summary>Gets attributed research findings, with provider links kept separate from verified quotes.</summary>
    [JsonIgnore]
    public ImmutableArray<ResearchFinding> Findings => ResearchFinding.Collect(this);

    /// <summary>Gets reported conflicts and differing field values for investigation.</summary>
    [JsonIgnore]
    public ImmutableArray<string> Discrepancies => Research is null ? [] : ResearchFinding.Conflicts(this);

    /// <summary>Gets research question coverage and outstanding decisions.</summary>
    [JsonIgnore]
    public ResearchCoverage? Coverage => ResearchCoverage.Analyze(this);

    /// <summary>Gets source provenance, freshness and groups of related observations.</summary>
    [JsonIgnore]
    public ImmutableArray<ResearchSourceQuality> SourceQuality => Research is null ? []
        : ResearchSourceQuality.Assess(Evidence.SelectMany(entry => entry.Sources), Updated);

    /// <summary>Gets evidence strength and limiting factors for research conclusions.</summary>
    [JsonIgnore]
    public ImmutableArray<ResearchConfidence> Confidence => ResearchConfidence.Assess(this);

    /// <summary>Gets the specialist assignments for the current plan.</summary>
    [JsonIgnore]
    public ImmutableArray<AgentAssignment> Assignments => TeamSupervisor.Assign(this);

    /// <summary>Gets committed handoffs and their original claim references.</summary>
    [JsonIgnore]
    public ImmutableArray<AgentResult> AgentResults => TeamWorkspace.Publish(this);

    /// <summary>Gets comparable research measurements when this is an investigation.</summary>
    [JsonIgnore]
    public ResearchMetrics? Metrics => ResearchMetrics.Measure(this);

    /// <summary>Gets the dependency stages of the current plan in order.</summary>
    [JsonIgnore]
    public string Graph => string.Concat(Steps.Select((step, index) =>
        (index == 0 ? string.Empty : Parallel && WorkGraph.Concurrent(step) ? " + " : " → ")
        + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>Gets the measured evidence for steps created with structured task support.</summary>
    public ImmutableArray<WorkEvidence> Evidence { get; init; } = [];

    internal object History() => Research?.Team == true ? TeamWorkspace.Handoffs(this)
        : Steps.Zip(Results, (step, result) => new { step, result })
        .Select((entry, index) => new
        {
            entry.step,
            entry.result,
            findings = Evidence.FirstOrDefault(evidence => evidence.Step == index + 1)
        });

    /// <summary>Gets the content-free failure location, cleared when a new attempt starts.</summary>
    public WorkFailure? Failure { get; init; }

    /// <summary>Gets the total token cost estimate only if every attempted request can be priced.</summary>
    [JsonIgnore]
    public decimal? EstimatedUsd => Timeline.Length == Requests && Requests > 0
        && Timeline.All(entry => entry.EstimatedUsd.HasValue) ? Timeline.Sum(entry => entry.EstimatedUsd) : null;

    /// <summary>Gets whether an executor owns or last owned this task.</summary>
    [JsonIgnore]
    public bool Active => IsActive;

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
