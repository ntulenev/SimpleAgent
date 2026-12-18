using System.Collections.Immutable;
using SimpleAgent.Models.Tasks;

namespace SimpleAgent.Hosting;

/// <summary>Checks an isolated read before its facts become inputs to a later step.</summary>
internal static class WorkReadRepair
{
    internal static ImmutableArray<WorkFact>? Recover(WorkItem item, WorkEvidence entry)
    {
        if (item.FixedOperands || item.Files.Length != PAIR || item.Skill is not null || !item.Notes.IsEmpty
            || item.KnowledgeCount != 0 || !item.Replies.IsEmpty || item.UseWorkflow
            || WorkFinalizer.Unsupported(item.Goal)
            || entry.Sources is not [var source] || source.Truncated || !entry.Questions.IsEmpty
            || !entry.Conflicts.IsEmpty || entry.NeedsLookup || !entry.Assumptions.IsEmpty
            || WorkConstraints.Read(item) is not { } constraints
            || constraints.Result == WorkResultKind.General && !constraints.AllowUnknown && !constraints.AllowAmbiguous)
        {
            return null;
        }
        var rows = WorkRow.Read(item, entry).Where(row => row.Matches(constraints)).ToArray();
        if (rows.Length is 0 or > WorkFact.MAX_FACTS || rows.All(row => row.Fact is not null)
            || rows.Any(row => row.Row.Unavailable) && !constraints.AllowUnknown
            || rows.Select(row => row.Key).Distinct().Count() != rows.Length
            || rows.Length > 1 && constraints.Result != WorkResultKind.Name)
        {
            return null;
        }
        // Preserve already selected candidates and their ordinals for downstream report templates.
        var existing = rows.Any(row => row.Fact is not null) ? entry.Facts : ImmutableArray<WorkFact>.Empty;
        var missing = rows.Where(row => row.Fact is null).ToArray();
        if (existing.Length + missing.Length > WorkFact.MAX_FACTS)
        {
            return null;
        }
        var facts = existing.AddRange(missing.Select((row, i) =>
            WorkFact.Create(FactId.Create(entry.Step, existing.Length + i + 1), row.Source.Key, row.Quote)));
        if (constraints.Result == WorkResultKind.Integer
            && WorkOperand.Select(item, entry with { Facts = facts }) is null)
        {
            return null;
        }
        return facts;
    }

    internal static WorkRepair? Describe(WorkItem item, WorkEvidence evidence, WorkFinding finding)
    {
        string? code = finding.Kind switch
        {
            WorkFindingKind.InvalidRows => INVALID_ROWS,
            WorkFindingKind.MissingCandidate => MISSING_CANDIDATE,
            WorkFindingKind.InvalidOperand => INVALID_OPERAND,
            _ => null
        };
        if (code is null || WorkDocuments.Binding(item, item.Steps[evidence.Step - 1]) is not { } document)
        {
            return null;
        }
        var filter = Fields(item, evidence, document);
        return new(code, finding.Reference?.Value, filter?.Category, filter?.Condition);
    }

    internal static WorkRepair? Issue(WorkItem item, string document) =>
        item.PendingDraft is { Issue: { } issue } draft && draft.Evidence.Step > 0
        && draft.Evidence.Step <= item.Steps.Length
        && WorkDocuments.Binding(item, item.Steps[draft.Evidence.Step - 1]) == document ? issue : null;

    internal static WorkFinding? Check(WorkItem item, WorkEvidence evidence)
    {
        if (evidence.Step < 1 || evidence.Step >= item.Steps.Length
            || WorkDocuments.Binding(item, item.Steps[evidence.Step - 1]) is not { } document
            || WorkConstraints.Read(item) is not { } constraints)
        {
            return null;
        }
        var observations = evidence.Sources.Where(source => source.Covers(document)).ToArray();
        if (!observations.SelectMany(WorkRecord.Lines).Any(line => WorkRecord.Parse(line) is not null))
        {
            return null;
        }
        if (!evidence.Structured)
        {
            return new(FORMAT, WorkFindingKind.InvalidRows);
        }
        if (evidence.Facts.IsEmpty)
        {
            return null;
        }
        bool Eligible(WorkFact fact) => observations.Any(source => source.Key == fact.SourceKey
            && WorkRecord.Parse(fact.Quote) is not null && WorkRecord.Eligible(constraints, source, fact.Quote));

        var ids = WorkFact.References(evidence.Step).ToHashSet();
        for (int index = evidence.Step; index < item.Steps.Length; index++)
        {
            if (WorkFormula.Parse(item, item.Steps, index) is not { } formula)
            {
                continue;
            }
            foreach (var id in new[] { formula.Left, formula.Right }.Where(ids.Contains))
            {
                var selected = evidence.Operand?.Reference ?? id;
                if (evidence.Facts.FirstOrDefault(fact => fact.Key == selected) is not { } input || !Eligible(input))
                {
                    return new(OPERAND + id.Value, WorkFindingKind.InvalidOperand, id);
                }
            }
        }
        return constraints.Result == WorkResultKind.Name && !evidence.Facts.Any(Eligible)
            ? new(SELECTION, WorkFindingKind.MissingCandidate) : null;
    }

    internal static WorkRecordFilter? Filters(WorkItem item, string document) =>
        item.PendingDraft is { } draft ? Fields(item, draft.Evidence, document) : null;

    private static WorkRecordFilter? Fields(WorkItem item, WorkEvidence rejected, string document)
    {
        if (WorkConstraints.Read(item) is not { } constraints)
        {
            return null;
        }
        // Only project fields already present in this reader's observation and the original question.
        var matches = WorkRow.Read(item, rejected)
            .Where(record => record.Document == document && record.Matches(constraints))
            .Select(record => new WorkRecordFilter(record.Row.Category, record.Row.Condition))
            .Distinct().Take(AMBIGUOUS).ToArray();
        return matches is [var filters] ? filters : null;
    }

    internal static bool CannotRetry(WorkItem item, WorkFinding finding) =>
        (finding.Kind is WorkFindingKind.InvalidRows or WorkFindingKind.MissingCandidate
            or WorkFindingKind.InvalidOperand)
        && (item.Budget.Tools <= 0 || item.Budget.Requests < RETRY_AND_REPORT);

    private const int PAIR = 2;
    private const int AMBIGUOUS = 2;
    private const int RETRY_AND_REPORT = 3;
    private const string OPERAND =
        "Read this file again. The calculation needs the exact subject and condition in the row at fact ";
    private const string SELECTION =
        "No candidate meets the local category and condition. Read this file again and keep all eligible rows.";
    private const string INVALID_ROWS = "invalid_rows";
    private const string MISSING_CANDIDATE = "missing_candidate";
    private const string INVALID_OPERAND = "invalid_operand";
    private const string FORMAT =
        "Read this file again. Return each complete coded row exactly once, without headers or separate cells.";
}
