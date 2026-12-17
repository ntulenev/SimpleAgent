using SimpleAgent.Models.Tasks;

namespace SimpleAgent.Hosting;

/// <summary>A unique document row selected after a checked read for a planned cross-document calculation.</summary>
/// <param name="Key">Stable identity of the row in the approved document revision.</param>
/// <param name="FactId">Local reference to its selected quotation in this run.</param>
public sealed record WorkOperand(string Key, string FactId)
{
    /// <summary>Gets the fact identifier in the original checkpoint format.</summary>
    public string FactId
    {
        get => Reference.Value;
        init => Reference = new FactId(value);
    }

    internal FactId Reference { get; private init; } = new FactId(FactId);

    internal static WorkOperand? Select(WorkItem item, WorkEvidence evidence)
    {
        if (item.FixedOperands || item.Files.Length != READS || evidence.Step is < 1 or > READS
            || item.Steps.Length < MIN_STEPS || item.Skill is not null || !item.Notes.IsEmpty
            || item.KnowledgeCount != 0 || !item.Replies.IsEmpty
            || WorkConstraints.Read(item) is not { Result: WorkResultKind.Integer } constraints
            || WorkFinalizer.Unsupported(item.Goal)
            || WorkFormula.Parse(item, item.Steps, READS) is not { } first
            || WorkDocuments.Binding(item, item.Steps[0]) is not { } left
            || WorkDocuments.Binding(item, item.Steps[1]) is not { } right || left == right)
        {
            return null;
        }
        var references = WorkFact.References(evidence.Step).ToHashSet();
        if (references.Contains(first.Left) == references.Contains(first.Right))
        {
            return null;
        }
        var planned = references.Contains(first.Left) ? first.Left : first.Right;
        for (int i = READS + 1; i < item.Steps.Length - 1; i++)
        {
            if (WorkFormula.Parse(item, item.Steps, i) is not { } next
                || references.Contains(next.Left) && next.Left != planned
                || references.Contains(next.Right) && next.Right != planned)
            {
                return null;
            }
        }
        var rows = WorkRow.Read(item, evidence).Where(row => row.Matches(constraints)).Take(MULTIPLE).ToArray();
        return rows is [var match] && match.Fact is { } fact && !match.Row.Unavailable
            ? new WorkOperand(match.Key, fact.Key.Value) : null;
    }

    private const int READS = 2;
    private const int MULTIPLE = 2;
    private const int MIN_STEPS = 4;
}
