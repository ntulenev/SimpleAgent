using SimpleAgent.Models.Tasks;
using System.Collections.Immutable;
using System.Text.RegularExpressions;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>Explicit conditions derived from the question independently of planner output.</summary>
/// <param name="Result">Requested answer shape when identifiable.</param>
/// <param name="Terms">Question terms available for matching record fields.</param>
/// <param name="SharedSubject">Repeated operand subject if the question identifies one.</param>
/// <param name="AllowUnknown">Whether the question allows missing evidence as an outcome.</param>
/// <param name="AllowAmbiguous">Whether conflicting values may be the requested outcome.</param>
/// <param name="Dividend">Required intermediate operation for an explicit division of a sum or remainder.</param>
internal sealed record WorkConstraints(WorkResultKind Result, ImmutableArray<string> Terms, string? SharedSubject,
    bool AllowUnknown, bool AllowAmbiguous, ArithmeticOperation? Dividend)
{
    internal static WorkConstraints? Read(WorkItem item)
    {
        if (!item.Validate || item.Web || item.ConnectorId is not null)
        {
            return null;
        }
        return ReadQuestion(item.Goal);
    }

    internal static WorkConstraints ReadQuestion(string goal)
    {
        string question = goal.Split('\n')[0];
        var kind = _match.IsMatch(question) && _choice.IsMatch(question) ? WorkResultKind.Equality
            : _name.IsMatch(question) ? WorkResultKind.Name
            : _integer.IsMatch(question) ? WorkResultKind.Integer : WorkResultKind.General;
        var deduction = _deduction.Match(question);
        string? subject = WorkSubject.RepeatedName(question);
        if (subject is null && deduction.Success)
        {
            string target = deduction.Groups[1].Value;
            if (Contains(question[..deduction.Index], target))
            {
                subject = target;
            }
        }
        var dividend = RecordSelection.Dividend(question);
        return new(kind, [.. Words(question).Distinct(StringComparer.OrdinalIgnoreCase)], subject,
            _unknown.IsMatch(question), _ambiguous.IsMatch(question), dividend);
    }

    internal WorkConstraints ForRead(string step)
    {
        string instruction = step[(step.IndexOf(END_BINDING, StringComparison.Ordinal) + END_BINDING.Length)..];
        return this with
        {
            Terms = [.. Terms.Where(term => Contains(instruction, term))],
            SharedSubject = SharedSubject is { } subject && Contains(instruction, subject) ? subject : null,
            Dividend = null
        };
    }

    internal bool ReusesSubtrahend(string goal) =>
        Dividend is not null && RecordSelection.ReusesSubtrahend(goal);

    internal static void Validate(WorkItem item, ImmutableArray<string> steps)
    {
        if (Read(item) is not { } constraints)
        {
            return;
        }
        WorkSubject.Validate(item, steps, constraints.SharedSubject);
        if (constraints.Dividend is not { } operation)
        {
            return;
        }
        for (int index = item.Results.Length; index < steps.Length; index++)
        {
            if (WorkFormula.Parse(item, steps, index) is { Operation: ArithmeticOperation.Divide } division
                && (index == 0 || division.Left != FactId.Create(index, 1)
                    || WorkFormula.Parse(item, steps, index - 1)?.Operation != operation))
            {
                throw WorkPlanIssue.Invalid(
                    WorkPlanIssueCodes.FORMULA_DIVIDEND, "Use the preceding sum or difference as dividend.", index + 1);
            }
            if (constraints.ReusesSubtrahend(item.Goal)
                && WorkFormula.Parse(item, steps, index) is { Operation: ArithmeticOperation.Divide } quotient
                && WorkFormula.Parse(item, steps, index - 1)?.Right != quotient.Right)
            {
                throw WorkPlanIssue.Invalid(
                    WorkPlanIssueCodes.FORMULA_DIVISOR, "Divide by the quantity subtracted.", index + 1);
            }
        }
    }

    internal bool Mentions(string field) =>
        Words(field).All(word => Terms.Any(term => Equivalent(word, term)));

    internal static bool Contains(string text, string term) =>
        Words(text).Any(word => Equivalent(word, term));

    internal static bool Equivalent(string left, string right) => RecordSelection.Equivalent(left, right);

    internal static IEnumerable<string> Words(string text) => RecordSelection.Words(text);

    private const string END_BINDING = "] ";
    private const RegexOptions OPTIONS = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase
        | RegexOptions.NonBacktracking;
    private static readonly Regex _deduction = new(
        @"\bafter (?:deducting|subtracting|removing) ([\p{L}-]+) (?:with|that|which)\b", OPTIONS);
    private static readonly Regex _choice = new(@"\b(?:yes(?:,| or) no|да или нет)\b", OPTIONS);
    private static readonly Regex _match = new(@"\b(?:match|the same as|equal to|совпадают|совпадает)\b", OPTIONS);
    private static readonly Regex _name = new(@"\b(?:which|who|кто|какой|какая)\b.*\b(?:name|имя|название)\b", OPTIONS);
    private static readonly Regex _integer = new(@"\b(?:integer|whole number|целое число)\b", OPTIONS);
    private static readonly Regex _unknown = new(@"\b(?:or unknown|или неизвестно)\b", OPTIONS);
    private static readonly Regex _ambiguous = new(@"\b(?:or ambiguous|или неоднозначно)\b", OPTIONS);
}
