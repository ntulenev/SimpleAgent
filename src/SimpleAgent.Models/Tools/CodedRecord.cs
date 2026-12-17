using System.Globalization;
using System.Text.RegularExpressions;

namespace SimpleAgent.Models.Tools;

/// <summary>A coded observation whose last field carries the measured value or entity.</summary>
/// <param name="Category">Subject identified by the record.</param>
/// <param name="Condition">Status or measure of that subject.</param>
/// <param name="Value">Literal result field.</param>
public sealed record CodedRecord(string Category, string Condition, string Value)
{
    /// <summary>Reads one complete four-field record with an alphanumeric code.</summary>
    /// <param name="quote">A line or cell from a verified document read.</param>
    public static CodedRecord? Parse(string quote)
    {
        ArgumentNullException.ThrowIfNull(quote);
        if (quote.IndexOfAny(['\r', '\n']) >= 0)
        {
            return null;
        }
        var fields = quote.Split(SEPARATOR, StringSplitOptions.TrimEntries);
        return fields is [var code, var subject, var condition, var value] && code.Any(char.IsAsciiDigit)
            && code.All(c => char.IsLetterOrDigit(c) || c is DASH or UNDERSCORE) && subject.Any(char.IsLetter)
            && condition.Any(char.IsLetter) && value.Length > 0
            ? new(subject, condition, value) : null;
    }

    /// <summary>Compares decimal observations or literal names, preserving zero-padded identifiers.</summary>
    /// <param name="left">First observed value.</param>
    /// <param name="right">Second observed value.</param>
    public static bool EqualValues(string left, string right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return left.Equals(right, StringComparison.OrdinalIgnoreCase)
            || left.Length <= EXACT_LENGTH && right.Length <= EXACT_LENGTH
                && _number.IsMatch(left) && _number.IsMatch(right)
                && decimal.TryParse(left, NUMBER, CultureInfo.InvariantCulture, out var a)
                && decimal.TryParse(right, NUMBER, CultureInfo.InvariantCulture, out var b) && a == b;
    }

    internal static bool Supported(string question, string value, IReadOnlyList<string> records)
    {
        if (records is not [var a, var b] || Parse(a) is not { } left || Parse(b) is not { } right)
        {
            return true;
        }
        string goal = question.Split(LINE_END)[0];
        if (RequestedResult.IsUnavailable(left.Value) || RequestedResult.IsUnavailable(right.Value))
        {
            return !_choice.IsMatch(goal) && !_ambiguous.IsMatch(goal) && !_name.IsMatch(goal)
                && !_unknown.IsMatch(goal);
        }
        if (_ambiguous.IsMatch(goal))
        {
            return left.SameField(right) && (EqualValues(left.Value, right.Value)
                ? left.Value.Equals(value, StringComparison.OrdinalIgnoreCase) : _conflict.IsMatch(value));
        }
        if (_name.IsMatch(goal))
        {
            return left.Value.Equals(value, StringComparison.OrdinalIgnoreCase)
                && right.Value.Equals(value, StringComparison.OrdinalIgnoreCase);
        }
        return Comparison(goal, left, right) is not { } expected
            || value.Equals(expected, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool RequestsName(string goal) => _name.IsMatch(goal);

    internal static bool CanRender(string goal, CodedRecord left, CodedRecord right)
    {
        if (_unsupported.IsMatch(goal))
        {
            return false;
        }
        if (RequestedResult.IsUnavailable(left.Value) || RequestedResult.IsUnavailable(right.Value))
        {
            return _unknown.IsMatch(goal) && left.Category.Equals(right.Category, StringComparison.OrdinalIgnoreCase);
        }
        if (RequestsName(goal))
        {
            return left.Value.Equals(right.Value, StringComparison.OrdinalIgnoreCase);
        }
        return _ambiguous.IsMatch(goal) ? left.SameField(right)
            : left.Category.Equals(right.Category, StringComparison.OrdinalIgnoreCase)
                && Comparison(goal, left, right) is not null;
    }

    internal static string? Comparison(string goal, CodedRecord left, CodedRecord right)
    {
        var choice = _choice.Match(goal);
        if (!choice.Success || !_compare.IsMatch(goal) || _unsupported.IsMatch(goal)
            || RequestedResult.IsUnavailable(left.Value) || RequestedResult.IsUnavailable(right.Value))
        {
            return null;
        }
        bool equal = EqualValues(left.Value, right.Value);
        return choice.Groups[ENGLISH].Success ? equal ? YES : NO : equal ? YES_RU : NO_RU;
    }

    /// <summary>Checks whether two values describe the same subject and measure.</summary>
    /// <param name="other">Record to compare.</param>
    public bool SameField(CodedRecord other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Category.Equals(other.Category, StringComparison.OrdinalIgnoreCase)
            && Condition.Equals(other.Condition, StringComparison.OrdinalIgnoreCase);
    }

    private const int EXACT_LENGTH = 28;
    private const char DASH = '-';
    private const char UNDERSCORE = '_';
    private const char SEPARATOR = '|';
    private const char LINE_END = '\n';
    private const string YES = "yes";
    private const string NO = "no";
    private const string YES_RU = "да";
    private const string NO_RU = "нет";
    private const string ENGLISH = "english";
    private const NumberStyles NUMBER = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign;
    private const RegexOptions OPTIONS = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase
        | RegexOptions.NonBacktracking;
    private static readonly Regex _number = new(@"\A-?(?:0|[1-9]\d*)(?:\.\d+)?\z", OPTIONS);
    private static readonly Regex _choice = new(@"\b(?:(?<english>yes(?:,| or) no)|да или нет)\b", OPTIONS);
    private static readonly Regex _compare = new(@"\b(match|the same as|equal to|совпадают|совпадает)\b", OPTIONS);
    private static readonly Regex _unsupported = new(
        @"\b(not|never|except|unless|ignore|approximately|within|rounded|не|кроме)\b", OPTIONS);
    private static readonly Regex _unknown = new(@"\b(or unknown|или неизвестно)\b", OPTIONS);
    private static readonly Regex _ambiguous = new(@"\b(or ambiguous|или неоднозначно)\b", OPTIONS);
    private static readonly Regex _conflict = new(@"\A(ambiguous|неоднозначно)\z", OPTIONS);
    private static readonly Regex _name = new(@"\b(which|who|кто|какой|какая)\b.*\b(name|имя|название)\b", OPTIONS);
}
