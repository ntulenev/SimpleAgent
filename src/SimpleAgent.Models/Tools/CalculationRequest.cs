using System.Globalization;
using System.Text.RegularExpressions;

namespace SimpleAgent.Models.Tools;

/// <summary>Recognizes explicit calculator instructions and the numeric result that needs evidence.</summary>
public static class CalculationRequest
{
    /// <summary>Returns the numeric result to verify, or null for a nonnumeric or unrestricted response.</summary>
    /// <param name="question">Original user instruction.</param>
    /// <param name="answer">Proposed answer including any subsequent evidence lines.</param>
    public static decimal? RequiredValue(string question, string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(question);
        if (!_requested.IsMatch(question) || _negative.IsMatch(question))
        {
            return null;
        }
        string first = answer.TrimStart().Split('\n')[0].Trim();
        var label = _label.Match(first);
        var values = _number.Matches(first[label.Length..]);
        if (values.Count == 0 || label.Success && _conditional.IsMatch(question)
            && first[label.Length..][..values[0].Index].Any(char.IsLetter))
        {
            return null;
        }
        var result = label.Success ? values[0] : values[^1];
        return decimal.TryParse(result.Value.Replace(COMMA, DOT).Replace(MINUS, DASH), NUMBER_STYLE,
            CultureInfo.InvariantCulture, out decimal number) ? number : null;
    }

    private const char MINUS = '−';
    private const char DASH = '-';
    private const char COMMA = ',';
    private const char DOT = '.';
    private const NumberStyles NUMBER_STYLE = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
    private const RegexOptions OPTIONS = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
    private const string USE = @"(?:use|call|invoke)\s+(?:the\s+)?calculator|" +
        @"(?:используй|вызови)(?:те)?\s+калькулятор";
    private static readonly Regex _requested = new(@"\b(?:" + USE + @")\b", OPTIONS);
    private static readonly Regex _negative = new(@"\b(?:not|never|don't|не)\s+(?:" + USE + @")\b", OPTIONS);
    private static readonly Regex _conditional = new(@"\b(?:for arithmetic|для вычислений)\b", OPTIONS);
    private static readonly Regex _label = new(@"^(?:result|answer|ответ|результат)\s*:\s*", OPTIONS);
    private static readonly Regex _number = new(@"(?<![\p{L}\d_])[-+−]?\d+(?:[.,]\d+)?(?![\p{L}\d_])", OPTIONS);
}
