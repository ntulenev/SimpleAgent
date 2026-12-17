using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>A complete coded record with the category and condition separate from its reported value.</summary>
/// <param name="Category">Subject or group named by the source.</param>
/// <param name="Condition">Status or measure applied to that subject.</param>
/// <param name="Value">Literal result field of the row.</param>
internal sealed record WorkRecord(string Category, string Condition, string Value)
{
    internal static WorkRecord? Parse(string quote) => CodedRecord.Parse(quote) is { } row
        ? new(row.Category, row.Condition, row.Value) : null;

    internal static IEnumerable<string> Lines(WorkSource source) =>
        DocumentRecords.Complete(source.Tool, source.Excerpt, source.Cells, source.Truncated);

    internal static bool Eligible(WorkConstraints constraints, WorkSource source, string quote)
    {
        var rows = Lines(source).Select(line => line.Trim()).ToArray();
        var records = rows.Select(CodedRecord.Parse).OfType<CodedRecord>().ToArray();
        if (records.Length == 0)
        {
            return Parse(quote) is null;
        }
        if (CodedRecord.Parse(quote) is not { } selected || !rows.Contains(quote.Trim(), StringComparer.Ordinal))
        {
            return false;
        }
        if (constraints.SharedSubject is { } subject && !WorkConstraints.Contains(selected.Category, subject))
        {
            return false;
        }
        return RecordSelection.Eligible(selected, records, constraints.Terms,
            constraints.AllowUnknown || constraints.AllowAmbiguous);
    }

    internal static bool Supports(WorkConstraints constraints, string value, IReadOnlyList<string> records)
    {
        bool unknown = IsUnknown(value);
        bool ambiguous = IsAmbiguous(value);
        if (records is not [var first, var second]
            || Parse(first) is not { } left || Parse(second) is not { } right)
        {
            return !(unknown && constraints.AllowUnknown || ambiguous && constraints.AllowAmbiguous);
        }
        if (left.Unavailable || right.Unavailable)
        {
            return constraints.AllowUnknown && unknown;
        }
        if (unknown)
        {
            return false;
        }
        bool equal = CodedRecord.EqualValues(left.Value, right.Value);
        if (constraints.AllowAmbiguous)
        {
            return left.SameField(right) && (equal
                ? value.Equals(left.Value, StringComparison.OrdinalIgnoreCase) : ambiguous);
        }
        if (ambiguous)
        {
            return false;
        }
        return constraints.Result switch
        {
            WorkResultKind.Name => equal && value.Equals(left.Value, StringComparison.OrdinalIgnoreCase),
            WorkResultKind.Equality =>
                value.Equals(equal ? YES : NO, StringComparison.OrdinalIgnoreCase)
                || value.Equals(equal ? YES_RU : NO_RU, StringComparison.OrdinalIgnoreCase),
            _ => true
        };
    }

    internal bool Unavailable => RequestedResult.IsUnavailable(Value);

    internal static bool IsUnknown(string value) =>
        value.Equals(UNKNOWN, StringComparison.OrdinalIgnoreCase)
        || value.Equals(UNKNOWN_RU, StringComparison.OrdinalIgnoreCase);

    internal static bool IsAmbiguous(string value) =>
        value.Equals(AMBIGUOUS, StringComparison.OrdinalIgnoreCase)
        || value.Equals(AMBIGUOUS_RU, StringComparison.OrdinalIgnoreCase);

    private bool SameField(WorkRecord other) =>
        Category.Equals(other.Category, StringComparison.OrdinalIgnoreCase)
        && Condition.Equals(other.Condition, StringComparison.OrdinalIgnoreCase);

    internal static bool MissingOperand(WorkItem item, WorkFormula formula)
    {
        if (WorkConstraints.Read(item) is not { AllowUnknown: true } constraints
            || item.Steps.Length != item.Results.Length + CALCULATION_AND_REPORT
            || item.Evidence is not [var first, var second] || formula.Left == formula.Right)
        {
            return false;
        }
        var operands = new[] { formula.Left, formula.Right };
        var facts = new List<string>();
        foreach (var entry in new[] { first, second })
        {
            var inputs = entry.Facts.Where(fact => operands.Contains(fact.Key)).ToArray();
            if (inputs is not [var input] || Parse(input.Quote) is null
                || entry.Sources.FirstOrDefault(source => source.Key == input.SourceKey && source.Document)
                    is not { } source || !Eligible(constraints, source, input.Quote)
                || !Lines(source).Contains(input.Quote, StringComparer.Ordinal))
            {
                return false;
            }
            facts.Add(input.Quote);
        }
        return Supports(constraints, UNKNOWN, facts);
    }

    private const int CALCULATION_AND_REPORT = 2;
    private const string UNKNOWN = "unknown";
    private const string UNKNOWN_RU = "неизвестно";
    private const string AMBIGUOUS = "ambiguous";
    private const string AMBIGUOUS_RU = "неоднозначно";
    private const string YES = "yes";
    private const string NO = "no";
    private const string YES_RU = "да";
    private const string NO_RU = "нет";
}
