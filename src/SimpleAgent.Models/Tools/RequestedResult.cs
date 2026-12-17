using System.Text.RegularExpressions;

namespace SimpleAgent.Models.Tools;

/// <summary>Validates an explicitly requested result field separately from its supporting records.</summary>
public static class RequestedResult
{
    /// <summary>Recognizes an explicit labelled answer template.</summary>
    /// <param name="question">Original user instruction.</param>
    public static bool IsRequested(string question)
    {
        ArgumentNullException.ThrowIfNull(question);
        return _format.IsMatch(question);
    }

    /// <summary>Checks the requested label, scalar type and ordered evidence lines.</summary>
    /// <param name="question">Original instruction specifying a labelled result and exact records.</param>
    /// <param name="answer">Proposed final response.</param>
    /// <param name="records">Verified rows, one per named file in the requested order.</param>
    public static bool Supported(string question, string answer, IReadOnlyList<string> records)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(question);
        var requested = _format.Match(question);
        if (!requested.Success)
        {
            return true;
        }

        string[] lines = answer.ReplaceLineEndings("\n").Split('\n',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string prefix = requested.Groups[LABEL].Value;
        if (lines.Length == 0 || !lines[0].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        string value = lines[0][prefix.Length..].Trim();
        if (value.Length == 0 || records.Count > 0 && _threeLines.IsMatch(question)
            && !lines.Skip(1).SequenceEqual(records, StringComparer.Ordinal))
        {
            return false;
        }

        if (_unknown.IsMatch(value) && _allowUnknown.IsMatch(question))
        {
            return records.Any(record => record.Contains(PIPE)
                && IsUnavailable(record[(record.LastIndexOf(PIPE) + 1)..].Trim()));
        }
        if (!CodedRecord.Supported(question, value, records))
        {
            return false;
        }
        if (_integer.IsMatch(question))
        {
            return _whole.IsMatch(value);
        }
        if (_yesNo.IsMatch(question))
        {
            return _yesNo.Match(question).Groups[ENGLISH].Success
                ? _englishChoice.IsMatch(value) : _russianChoice.IsMatch(value);
        }
        if (!_name.IsMatch(question))
        {
            return true;
        }
        return value.IndexOfAny([PIPE, TAB]) < 0 && records.Where(row => row.IndexOfAny([PIPE, TAB]) >= 0)
            .All(row => row.Split([PIPE, TAB], StringSplitOptions.TrimEntries)
                .Contains(value, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Formats a scalar decision and two verbatim records in their requested order.</summary>
    /// <param name="prefix">Requested label including its colon.</param>
    /// <param name="value">Decision without a display label.</param>
    /// <param name="first">Complete record from the first source.</param>
    /// <param name="second">Complete record from the second source.</param>
    public static string RenderReport(string prefix, string value, string first, string second)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        return $"{prefix} {value}\n{first}\n{second}";
    }

    internal static string? ReportLabel(string question) =>
        _threeLines.IsMatch(question) && _format.Match(question) is { Success: true } match
            ? match.Groups[LABEL].Value : null;

    /// <summary>Corrects a binary equality result while preserving both confirmed source lines.</summary>
    /// <param name="question">Request for a direct, labelled comparison.</param>
    /// <param name="answer">Original model answer.</param>
    /// <param name="records">Two unambiguous records from successful reads in requested order.</param>
    public static string CorrectComparison(string question, string answer, IReadOnlyList<string> records)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(records);
        if (records is not [var a, var b] || CodedRecord.Parse(a) is not { } left
            || CodedRecord.Parse(b) is not { } right || !_threeLines.IsMatch(question)
            || !left.Category.Equals(right.Category, StringComparison.OrdinalIgnoreCase)
            || CodedRecord.Comparison(question.Split(LINE_END)[0], left, right) is not { } expected
            || !_format.IsMatch(question))
        {
            return answer;
        }
        var lines = answer.ReplaceLineEndings("\n").Split(LINE_END, StringSplitOptions.TrimEntries);
        string prefix = _format.Match(question).Groups[LABEL].Value;
        if (lines is not [var first, var leftLine, var rightLine]
            || !first.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || leftLine != a || rightLine != b)
        {
            return answer;
        }
        string before = first[prefix.Length..].Trim();
        if (before.Equals(expected, StringComparison.OrdinalIgnoreCase)
            || !_englishChoice.IsMatch(before) && !_russianChoice.IsMatch(before))
        {
            return answer;
        }
        string corrected = RenderReport(prefix, expected, a, b);
        return Supported(question, corrected, records) ? corrected : answer;
    }

    /// <summary>Recognizes an explicit missing value in the final field of a record.</summary>
    /// <param name="value">Trimmed field text from the source.</param>
    public static bool IsUnavailable(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return _missing.Contains(value);
    }

    private const char LINE_END = '\n';
    private const char PIPE = '|';
    private const char TAB = '\t';
    private const string ENGLISH = "english";
    private const string LABEL = "label";
    private const RegexOptions OPTIONS = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex _unknown = new(@"\A(?:unknown|неизвестно)\z", OPTIONS);
    private static readonly Regex _allowUnknown = new(@"\b(?:or unknown|или неизвестно)\b", OPTIONS);
    private static readonly HashSet<string> _missing = new(StringComparer.OrdinalIgnoreCase)
    {
        "unknown", "неизвестно", "pending", "not recorded", "unavailable", "not provided", "нет данных", "не указано"
    };
    private static readonly Regex _format = new(
        @"\b(?<label>(?:result|answer|результат|ответ):)\s*<(?:answer|result|value|name|ответ|значение)>", OPTIONS);
    private static readonly Regex _threeLines = new(
        @"\b(?:(?:three|3)\s+(?:plain\s+)?lines|(?:три|3)\s+строки)\b", OPTIONS);
    private static readonly Regex _integer = new(@"\b(?:an integer|whole number|целое число)\b", OPTIONS);
    private static readonly Regex _whole = new(@"\A[-+−]?[0-9]+\z", OPTIONS);
    private static readonly Regex _yesNo = new(@"\b(?:(?<english>yes or no)|да или нет)\b", OPTIONS);
    private static readonly Regex _englishChoice = new(@"\A(?:yes|no)\z", OPTIONS);
    private static readonly Regex _russianChoice = new(@"\A(?:да|нет)\z", OPTIONS);
    private static readonly Regex _name = new(
        @"\b(?:(?:give|return|provide)\s+(?:[\p{L}-]+\s+){0,3}name|(?:укажи|назови)\s+(?:имя|название))\b", OPTIONS);
}
