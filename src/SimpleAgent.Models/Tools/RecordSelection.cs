using System.Text.RegularExpressions;

namespace SimpleAgent.Models.Tools;

/// <summary>Matches explicit document fields and arithmetic dependencies in a paired request.</summary>
public static class RecordSelection
{
    /// <summary>Checks a quoted record against complete rows from its own source.</summary>
    /// <param name="selected">Parsed quote already verified verbatim by the caller.</param>
    /// <param name="rows">Complete records in the same document.</param>
    /// <param name="terms">Question terms applicable to this read.</param>
    /// <param name="unique">Whether the field must have a single consistent value.</param>
    public static bool Eligible(CodedRecord selected, IEnumerable<CodedRecord> rows,
        IEnumerable<string> terms, bool unique)
    {
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentNullException.ThrowIfNull(rows);
        var words = terms.ToArray();
        bool Mentions(string field) => Words(field).All(word => words.Any(term => Equivalent(word, term)));
        bool category = Mentions(selected.Category);
        bool condition = Mentions(selected.Condition);
        foreach (var row in rows)
        {
            if (!category && Mentions(row.Category) || !condition && Mentions(row.Condition)
                || unique && row.SameField(selected) && !CodedRecord.EqualValues(row.Value, selected.Value))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Identifies the intermediate operation required by an explicit division instruction.</summary>
    /// <param name="question">The original user question.</param>
    public static ArithmeticOperation? Dividend(string question)
    {
        ArgumentNullException.ThrowIfNull(question);
        string goal = question.Split(LINE_END)[0];
        return _sum.IsMatch(goal) ? ArithmeticOperation.Add
            : _remainder.IsMatch(goal) && _subtract.IsMatch(goal) ? ArithmeticOperation.Subtract : null;
    }

    /// <summary>Checks whether the subtracted quantity must also be the divisor.</summary>
    /// <param name="question">The original user question.</param>
    public static bool ReusesSubtrahend(string question)
    {
        ArgumentNullException.ThrowIfNull(question);
        return Dividend(question) == ArithmeticOperation.Subtract && _sameDivisor.IsMatch(question.Split(LINE_END)[0]);
    }

    /// <summary>Verifies that a requested division uses an observed sum or difference of the cited amounts.</summary>
    /// <param name="question">Original user question.</param>
    /// <param name="operation">Required dividend operation.</param>
    /// <param name="attempts">Successful calculator calls in execution order.</param>
    /// <param name="first">First quoted amount.</param>
    /// <param name="second">Second quoted amount.</param>
    /// <param name="expected">Reported numeric answer.</param>
    public static bool VerifiedDivision(string question, ArithmeticOperation operation,
        IEnumerable<Calculation> attempts,
        decimal first, decimal second, decimal expected)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(attempts);
        bool reuse = ReusesSubtrahend(question);
        var dividends = new HashSet<(decimal Amount, decimal Right)>();
        foreach (var call in attempts)
        {
            if (call.Operation == operation && (call.Left == first && call.Right == second
                || call.Left == second && call.Right == first))
            {
                dividends.Add((call.Value, call.Right));
            }
            if (call.Operation == ArithmeticOperation.Divide && call.Value == expected
                && (call.Right == first || call.Right == second)
                && dividends.Any(pair => pair.Amount == call.Left && (!reuse || pair.Right == call.Right)))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Compares a term with a possible plural form.</summary>
    /// <param name="left">First term.</param>
    /// <param name="right">Second term.</param>
    public static bool Equivalent(string left, string right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return left.Equals(right, StringComparison.OrdinalIgnoreCase)
            || Math.Min(left.Length, right.Length) >= MIN_STEM
                && (left.Equals(right + PLURAL, StringComparison.OrdinalIgnoreCase)
                    || right.Equals(left + PLURAL, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Splits a field or question into terms.</summary>
    /// <param name="text">Source text.</param>
    public static IEnumerable<string> Words(string text) => _word.Matches(text).Select(match => match.Value);

    private const char LINE_END = '\n';
    private const RegexOptions OPTIONS = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase
        | RegexOptions.NonBacktracking;
    private const int MIN_STEM = 3;
    private const string PLURAL = "s";
    private static readonly Regex _word = new(@"[\p{L}\p{N}_-]+", OPTIONS);
    private static readonly Regex _sum = new(@"\bdivide the sum by\b", OPTIONS);
    private static readonly Regex _remainder = new(@"\bdivide the remainder by\b", OPTIONS);
    private static readonly Regex _sameDivisor = new(@"\bdivide the remainder by the same\b", OPTIONS);
    private static readonly Regex _subtract = new(@"\bsubtract\b", OPTIONS);
}
