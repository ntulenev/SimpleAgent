using System.Text.RegularExpressions;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>Checks quantities and observed units in prose and detects numerical gaps in reported claims.</summary>
internal static class WorkQuantities
{
    internal static bool Supported(WorkClaim claim, WorkSource source)
    {
        var quoted = Values(claim.Quote);
        if (quoted.Count > 0 && !MatchesOccurrence(claim.Quote, source.Excerpt))
        {
            return false;
        }
        return Values(claim.Claim).All(value =>
        {
            string key = source.Tool == ToolNames.CALCULATOR ? value.Split(SEPARATOR)[0] + SEPARATOR : value;
            return quoted.Contains(key);
        });
    }

    private static bool MatchesOccurrence(string quote, string excerpt)
    {
        if (quote == excerpt)
        {
            return true;
        }
        var observed = _quantity.Matches(excerpt).ToDictionary(match => match.Index, match => match.Length);
        var quoted = _quantity.Matches(quote);
        int start = 0;
        while (start <= excerpt.Length - quote.Length)
        {
            int index = excerpt.IndexOf(quote, start, StringComparison.Ordinal);
            if (index < 0)
            {
                break;
            }
            if (quoted.All(match => observed.TryGetValue(index + match.Index, out int length)
                && length == match.Length))
            {
                return true;
            }
            start = index + 1;
        }
        return false;
    }

    internal static bool Covered(string answer, IEnumerable<WorkClaim> claims)
    {
        var lengths = new int[answer.Length];
        foreach (var claim in claims)
        {
            var quantities = _quantity.Matches(claim.Claim);
            int offset = 0;
            while (offset < answer.Length && claim.Claim.Length > 0)
            {
                int index = answer.IndexOf(claim.Claim, offset, StringComparison.Ordinal);
                if (index < 0)
                {
                    break;
                }
                foreach (Match quantity in quantities)
                {
                    int start = index + quantity.Index;
                    lengths[start] = Math.Max(lengths[start], quantity.Length);
                }
                offset = index + claim.Claim.Length;
            }
        }
        return _quantity.Matches(answer).All(match => lengths[match.Index] == match.Length);
    }

    private static HashSet<string> Values(string text) => _quantity.Matches(text).Select(match =>
        (match.Groups["sign"].Value + match.Groups["value"].Value).ToLowerInvariant()
            .Replace(COMMA, POINT).Replace(MINUS, DASH)
        + SEPARATOR + match.Groups["prefix"].Value.ToLowerInvariant()
        + match.Groups["unit"].Value.ToLowerInvariant()
        + match.Groups["scale"].Value.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);

    private const char COMMA = ',';
    private const char POINT = '.';
    private const char MINUS = '−';
    private const char DASH = '-';
    private const char SEPARATOR = '|';
    private const string CODES = "usd|eur|rub|gbp|chf|jpy|cny|cad|aud|inr|brl|sek|nok|dkk|pln|krw|" +
        "hkd|nzd|sgd|mxn|zar|aed|(?-i:TRY)|kzt|uah";
    private const string CURRENCY = @"(?:\p{Sc}|(?<!\w)(?:" + CODES + "))";
    private const string SPACE = @"[ \t\u00a0\u202f]*";
    // Preserve group separators in the key. Never assemble one value from separate claims.
    private const string INTEGER = @"(?:\d{1,3}(?:[ \u00a0\u202f]\d{3})+(?!\d)|\d+)";
    private const string NUMBER = @"[-+−]?" + INTEGER + @"(?:[.,]\d+)?(?:e[-+−]?\d+)?";
    private const string SCALE = @"(?:thousand|million|billion|trillion|тыс|млн|млрд|трлн)\b";
    private const string UNIT = @"%|‰|\p{Sc}|(?:" + CODES +
        @"|kg|g|mg|lb|km|cm|mm|m|ml|l|h|min|s|кг|г|мг|км|см|мм|м|мл|л|ч|мин|сек|руб)\b";
    private const string PATTERN = @"(?:(?<sign>[-+−]?)(?<prefix>" + CURRENCY + ")" + SPACE + @")?" +
        "(?<value>" + NUMBER + ")(?:" + SPACE + "(?<scale>" + SCALE + "))?" +
        "(?:" + SPACE + "(?<unit>" + UNIT + ")(?(scale)|(?:" + SPACE + "(?<scale>" + SCALE + "))?))?";
    // NonBacktracking can skip interior matches in long, flattened PDF passages.
    private static readonly Regex _quantity = new(PATTERN, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));
}
