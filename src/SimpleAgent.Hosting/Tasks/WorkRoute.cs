using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using SimpleAgent.Logic;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>A saved routing decision made before opening attachments or contacting the provider.</summary>
/// <param name="Strategy">Selected execution strategy.</param>
/// <param name="Reason">Explanation drawn from a fixed set without task content.</param>
public sealed record WorkRoute(WorkStrategy Strategy, string Reason)
{
    /// <summary>Gets the initial strategy when a limited recovery changed the route.</summary>
    public WorkStrategy? FallbackFrom { get; init; }

    internal bool IsValidFor(WorkItem item) =>
        Enum.IsDefined(Strategy) && !string.IsNullOrWhiteSpace(Reason)
        && (FallbackFrom is null || Strategy == WorkStrategy.CheckedSequential
            && FallbackFrom is WorkStrategy.Single or WorkStrategy.CheckedParallel)
        && Compatible(item.Web, item.ConnectorId is not null, !item.Notes.IsEmpty, item.Skill, item.KnowledgeCount,
            item.UseWorkflow)
        && (item.Policy is null || item.Parallel == (Strategy == WorkStrategy.CheckedParallel)
            && item.Validate == (Strategy != WorkStrategy.Single));

    private static bool Compatible(bool web, bool mcp, bool memory, string? skill, int references, bool workflow) =>
        !web && !mcp && !memory && skill is null && references == 0 && !workflow;

    internal static bool Supported(string path) => _extensions.Contains(Path.GetExtension(path));

    internal static WorkRoute? Choose(string goal, WorkSetup setup, WorkOptions limits, RunOptions run)
    {
        if (!setup.Adaptive)
        {
            return null;
        }
        if (setup.Validate || setup.Parallel || !Compatible(setup.Web, setup.Mcp, setup.Profile is not null,
            setup.Skill, setup.References.Count, run.UseWorkflow))
        {
            throw new ArgumentException(
                "Adaptive routing accepts local files and plan review. Use manual mode for other options.");
        }
        if (setup.Inputs.Count != PAIR || !setup.Inputs.All(Supported))
        {
            return new(WorkStrategy.Single, "Use one session outside the supported two-document layout.");
        }
        if (!_evidence.IsMatch(goal) && !(RequestedResult.IsRequested(goal)
            && setup.Inputs.All(path => DocumentRecords.Position(goal, Path.GetFileName(path)) >= 0)))
        {
            return new(WorkStrategy.Single, "No explicit request for record-level evidence.");
        }
        var constraints = WorkConstraints.ReadQuestion(goal);
        if (constraints.AllowUnknown || constraints.AllowAmbiguous)
        {
            return new(WorkStrategy.Single, "Keep potentially conflicting or missing evidence in one session.");
        }
        int tools = PAIR + REPAIR_READS + (constraints.Dividend is not null ? CHAIN : 1);
        int available = WorkBudget.ToolLimit(limits.MaxTools, run.AgentPolicies.MaxToolCalls);
        if (limits.MaxRequests < CHECKED_REQUESTS || available < tools || run.MaxTurns < READ_TURNS)
        {
            return new(WorkStrategy.Single, "Insufficient capacity for two checked reads, repair and synthesis.");
        }
        if (limits.MaxParallelism < PAIR)
        {
            return new(WorkStrategy.CheckedSequential, "The task permits only one worker at a time.");
        }
        if (_ordered.IsMatch(goal) || !_independent.IsMatch(goal))
        {
            return new(WorkStrategy.CheckedSequential, "The request does not establish independent reads.");
        }
        return new(WorkStrategy.CheckedParallel, "The request explicitly allows independent document reads.");
    }

    /// <summary>Gets the display label for the chosen strategy.</summary>
    [JsonIgnore]
    public string Label => Strategy switch
    {
        WorkStrategy.CheckedParallel => "Checked parallel",
        WorkStrategy.CheckedSequential => "Checked sequential",
        _ => "Single"
    };

    internal const string DIRECT_STEP = "Answer the original goal in one research session.";
    private const int PAIR = 2;
    private const int CHAIN = 2;
    private const int READ_TURNS = 2;
    private const int REPAIR_READS = 1;
    private const int PLAN_AND_REPORT = 2;
    private const int CHECKED_REQUESTS = PLAN_AND_REPORT + (PAIR + REPAIR_READS) * READ_TURNS;
    private const RegexOptions OPTIONS = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase
        | RegexOptions.NonBacktracking;
    private static readonly HashSet<string> _extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".pdf", ".xlsx"
    };
    private static readonly Regex _evidence = new(
        @"\b(?:(?:exact|verbatim|decisive|quoted) (?:records?|rows?|lines?|cells?|evidence)|" +
        @"(?:cite|quote) (?:both|each|the|every)|точн\p{L}* (?:строк\p{L}*|запис\p{L}*|ячейк\p{L}*)|" +
        @"(?:процитируй|цитат\p{L}*))\b", OPTIONS);
    private static readonly Regex _independent = new(
        @"\b(?:independent (?:reads|lookups)|(?:read|check|inspect)\b.{0,48}\bindependently|" +
        @"(?:read|check|inspect)\b.{0,48}\bin parallel|(?:прочитай|проверь|изучи)\b.{0,48}\b" +
        @"(?:параллельно|независимо)|(?:параллельно|независимо) (?:прочитай|проверь|изучи))\b", OPTIONS);
    private static readonly Regex _ordered = new(
        @"\b(?:sequential(?:ly)?|in order|one at a time|one by one|then (?:read|open|look up)|" +
        @"(?:do not|don't|never|not|avoid|no|не|без)\b.{0,48}\b(?:parallel|independent(?:ly)?|параллельно|" +
        @"независимо)|последовательно|по очереди|затем (?:прочти|открой|прочитай))\b", OPTIONS);
}
