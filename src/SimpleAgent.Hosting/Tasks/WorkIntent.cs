using System.Collections.Immutable;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>A bounded two-file goal with a unique requested field in each approved input.</summary>
/// <param name="Result">Requested result kind.</param>
/// <param name="AllowUnknown">Whether a missing observation can be reported.</param>
/// <param name="AllowAmbiguous">Whether disagreement is an expected result.</param>
/// <param name="Dividend">Required intermediate operation for an explicit arithmetic chain.</param>
/// <param name="Reads">File-specific filters derived from the question and structural hints.</param>
internal sealed record WorkIntent(WorkResultKind Result, bool AllowUnknown, bool AllowAmbiguous,
    ArithmeticOperation? Dividend, IReadOnlyDictionary<string, WorkRecordFilter> Reads)
{
    internal static WorkIntent? Create(WorkItem item, ImmutableArray<WorkSchema> schemas)
    {
        if (schemas.Length != PAIR || item.Files.Length != PAIR || item.FixedOperands || item.UseWorkflow
            || item.Skill is not null || !item.Notes.IsEmpty || !item.Replies.IsEmpty || item.KnowledgeCount != 0
            || !item.Results.IsEmpty || !item.Steps.IsEmpty || item.PendingDraft is not null
            || !WorkFinalizer.Requested(item.Goal) || WorkConstraints.Read(item) is not { } constraints
            || constraints.Result == WorkResultKind.General && !constraints.AllowAmbiguous && !constraints.AllowUnknown
            || !schemas.Select(schema => schema.Document).SequenceEqual(WorkDocuments.Names(item))
            || schemas.Any(schema => schema.Fields.Length != 1
                || DocumentRecords.Position(item.Goal, schema.Document) < 0))
        {
            return null;
        }
        var reads = schemas.ToDictionary(schema => schema.Document, schema => schema.Fields[0], StringComparer.Ordinal);
        return new(constraints.Result, constraints.AllowUnknown, constraints.AllowAmbiguous,
            constraints.Dividend, reads);
    }

    internal ImmutableArray<string> Bind(WorkItem item, ImmutableArray<string> steps)
    {
        if (steps.Length < MIN_STEPS || WorkDocuments.Binding(item, steps[0]) is not { } first
            || WorkDocuments.Binding(item, steps[1]) is not { } second || first == second
            || WorkDocuments.Binding(item, steps[^1]) is not null)
        {
            return steps;
        }
        for (int i = PAIR; i < steps.Length - 1; i++)
        {
            if (WorkFormula.Parse(item, steps, i) is null)
            {
                return steps;
            }
        }
        string Read(string document, string step)
        {
            var field = Reads[document];
            string prefix = WorkGraph.Concurrent(step) ? WorkGraph.PREFIX : string.Empty;
            return $"{prefix}[file:{document}] Read all matching records for {field.Category} | {field.Condition}.";
        }
        return steps.SetItem(0, Read(first, steps[0])).SetItem(1, Read(second, steps[1]));
    }

    private const int PAIR = 2;
    private const int MIN_STEPS = 3;
}
