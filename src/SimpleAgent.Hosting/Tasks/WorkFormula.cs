using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using SimpleAgent.Models.Tasks;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>A local decimal operation over two earlier fact references in a checked plan.</summary>
/// <param name="Operation">Arithmetic implemented by the shared calculator.</param>
/// <param name="Left">Identifier of the left operand.</param>
/// <param name="Right">Identifier of the right operand.</param>
internal sealed record WorkFormula(ArithmeticOperation Operation,
    [property: JsonRequired, JsonConverter(typeof(FactIdConverter))] FactId Left,
    [property: JsonRequired, JsonConverter(typeof(FactIdConverter))] FactId Right)
{
    internal static WorkFormula? Parse(WorkItem item, ImmutableArray<string> steps, int index)
    {
        string step = steps[index].Trim();
        bool parallel = WorkGraph.Concurrent(step);
        if (parallel)
        {
            step = step[WorkGraph.PREFIX.Length..].TrimStart();
        }
        if (!step.StartsWith(PREFIX, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var match = _formula.Match(step);
        if (!match.Success)
        {
            throw WorkPlanIssue.Invalid(WorkPlanIssueCodes.FORMULA_SYNTAX, "Invalid calculation syntax.", index + 1);
        }
        if (!item.Validate || parallel || index + 1 == steps.Length
            || WorkGraph.Concurrent(steps[index + 1]))
        {
            throw WorkPlanIssue.Invalid(WorkPlanIssueCodes.FORMULA_POSITION,
                "A checked calculation needs prior inputs and a later synthesis step.", index + 1);
        }
        FactId Reference(string key)
        {
            int number = int.Parse(match.Groups[key + "Step"].Value, CultureInfo.InvariantCulture);
            if (number > index)
            {
                throw WorkPlanIssue.Invalid(WorkPlanIssueCodes.FORMULA_REFERENCE,
                    "Calculation inputs must refer to earlier steps.", index + 1);
            }
            return new FactId(match.Groups[key].Value);
        }
        return new WorkFormula(Enum.Parse<ArithmeticOperation>(match.Groups["op"].Value, true),
            Reference("left"), Reference("right"));
    }

    internal WorkFormula Bind(WorkItem item)
    {
        if (item.FixedOperands)
        {
            return this;
        }
        FactId Resolve(FactId reference)
        {
            foreach (var entry in item.Evidence)
            {
                if (entry.Operand is { } saved && WorkFact.References(entry.Step).Contains(reference)
                    && WorkRow.Read(item, entry).Any(row => row.Key == saved.Key && row.Fact?.Key == saved.Reference))
                {
                    return saved.Reference;
                }
            }
            return reference;
        }
        return this with { Left = Resolve(Left), Right = Resolve(Right) };
    }

    internal static WorkFormula? Executed(WorkItem item, WorkEvidence entry) =>
        entry.ExecutedFormula ?? Parse(item, item.Steps, entry.Step - 1);

    internal static bool InputsCited(WorkItem item, ImmutableArray<WorkClaim> claims)
    {
        var required = new HashSet<FactId>();
        foreach (var entry in item.Evidence.Reverse())
        {
            if (entry.Facts.Length != 1 || entry.Step < 1 || entry.Step > item.Results.Length
                || !entry.Sources.Any(source => source.Tool == ToolNames.CALCULATOR))
            {
                continue;
            }
            var result = entry.Facts[0];
            if (!required.Contains(result.Key) && !claims.Any(claim => claim.SourceKey == result.SourceKey))
            {
                continue;
            }
            if (Executed(item, entry) is { } formula)
            {
                required.Remove(result.Key);
                required.Add(formula.Left);
                required.Add(formula.Right);
            }
        }
        foreach (var fact in item.Evidence.SelectMany(entry => entry.Facts))
        {
            if (required.Contains(fact.Key) && claims.Any(claim => claim.SourceKey == fact.SourceKey
                && claim.Quote == fact.Quote && claim.Claim.Contains(fact.Quote, StringComparison.Ordinal)))
            {
                required.Remove(fact.Key);
            }
        }
        return required.Count == 0;
    }

    internal bool MatchesMeasures(WorkItem item)
    {
        var constraints = WorkConstraints.Read(item);
        foreach (var entry in item.Evidence)
        {
            foreach (var fact in entry.Facts.Where(fact => fact.Key == Left || fact.Key == Right))
            {
                var source = entry.Sources.FirstOrDefault(s => s.Key == fact.SourceKey && s.Document);
                if (source is null)
                {
                    continue;
                }
                if (ConflictingSubject(item, fact, source)
                    || constraints is not null && !WorkRecord.Eligible(constraints, source, fact.Quote))
                {
                    return false;
                }
                var matches = source.Excerpt.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.TrimEntries)
                    .Where(row => RequestedMeasure(row, item.Goal)).ToArray();
                if (matches.Length > 0 && !matches.Contains(fact.Quote.Trim(), StringComparer.Ordinal))
                {
                    return false;
                }
            }
        }
        return true;
    }

    private bool ConflictingSubject(WorkItem item, WorkFact fact, WorkSource source)
    {
        // Only compare like records: code | subject | measure | amount.
        if (Record(fact.Quote) is not { } selected || Mentioned(item.Goal, selected.Subject))
        {
            return false;
        }
        var counterpart = fact.Key == Left ? Right : Left;
        var other = item.Evidence.SelectMany(entry => entry.Facts).FirstOrDefault(f => f.Key == counterpart);
        if (other is null || Record(other.Quote) is not { } requested || !Mentioned(item.Goal, requested.Subject))
        {
            return false;
        }

        IEnumerable<string> records = source.Tool switch
        {
            ToolNames.TABLE_READ => source.Cells,
            ToolNames.PDF_READ_PAGE => DocumentRecords.Read(source.Tool, source.Excerpt),
            ToolNames.READ_FILE => source.Excerpt.ReplaceLineEndings("\n").Split('\n'),
            _ => []
        };
        return records.Any(row => Record(row) is { } alternative
            && alternative.Subject.Equals(requested.Subject, StringComparison.OrdinalIgnoreCase)
            && alternative.Measure.Equals(selected.Measure, StringComparison.OrdinalIgnoreCase));
    }

    private static (string Subject, string Measure)? Record(string row)
    {
        var fields = row.Split(DELIMITER, StringSplitOptions.TrimEntries);
        return fields is [_, var subject, var measure, var amount]
            && subject.Any(char.IsLetter) && measure.Any(char.IsLetter) && _number.IsMatch(amount)
            ? (subject, measure) : null;
    }

    private static bool Mentioned(string goal, string value) =>
        Regex.IsMatch(goal, $@"(?<![\p{{L}}\p{{N}}_]){Regex.Escape(value)}(?![\p{{L}}\p{{N}}_])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool RequestedMeasure(string row, string goal)
    {
        var fields = row.Split(DELIMITER, StringSplitOptions.TrimEntries);
        if (fields is not [_, var measure, var value] || !measure.Any(char.IsLetter) || !_number.IsMatch(value))
        {
            return false;
        }
        return Mentioned(goal, measure);
    }

    internal WorkDraft? Evaluate(WorkItem item)
    {
        var facts = item.Evidence.SelectMany(entry => entry.Facts).ToDictionary(f => f.Key);
        if (!Operand(facts, Left, out decimal left) || !Operand(facts, Right, out decimal right))
        {
            return null;
        }
        Calculation calculation;
        try
        {
            calculation = Calculation.Evaluate(Operation, left, right);
        }
        catch (ArithmeticException)
        {
            return null;
        }
        string value = calculation.Value.ToString(CultureInfo.InvariantCulture);
        int step = item.Results.Length + 1;
        var id = SourceId.Create(step, 1);
        var source = new WorkSource(id.Value, ToolNames.CALCULATOR, $"{Left.Value}, {Right.Value}", value,
            calculation.Equation);
        return new WorkDraft(value, new WorkEvidence
        {
            Step = step,
            Structured = true,
            Fulfilled = true,
            ExecutedFormula = this,
            Claims = [WorkClaim.Resolve(value, value, id)],
            Sources = [source],
            Facts = [WorkFact.Create(FactId.Create(step, 1), id, value)]
        }, string.Empty);
    }

    private static bool Operand(IReadOnlyDictionary<FactId, WorkFact> facts, FactId key, out decimal value)
    {
        value = default;
        if (!facts.TryGetValue(key, out var fact))
        {
            return false;
        }
        string quote = fact.Quote;
        string field = quote[(quote.LastIndexOf(DELIMITER) + 1)..].Trim();
        const NumberStyles format = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        return field.Count(char.IsAsciiDigit) <= MAX_DIGITS && _number.IsMatch(field)
            && decimal.TryParse(field, format, CultureInfo.InvariantCulture, out value);
    }

    private const int MAX_DIGITS = 28;
    private const char DELIMITER = '|';
    internal const string PREFIX = "[calc:";
    private static readonly Regex _number = new(@"\A[+-]?[0-9]+(?:\.[0-9]+)?\z", RegexOptions.NonBacktracking);
    private static readonly Regex _formula = new(
        @"\A\[calc:(?<op>add|subtract|multiply|divide) (?<left>F(?<leftStep>[1-8])\.[1-8]) " +
        @"(?<right>F(?<rightStep>[1-8])\.[1-8])\]\z", RegexOptions.NonBacktracking);
}
