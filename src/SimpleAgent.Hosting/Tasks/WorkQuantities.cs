using System.Text.RegularExpressions;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>Checks quantities and observed units in prose and detects numerical gaps in reported claims.</summary>
internal static class WorkQuantities
{
    internal static bool Supported(WorkClaim claim, WorkSource source)
    {
        var quoted = Values(claim.Quote);
        var observed = Values(source.Excerpt);
        return Values(claim.Claim).All(value =>
        {
            string key = source.Tool == ToolNames.CALCULATOR ? value.Split(SEPARATOR)[0] + SEPARATOR : value;
            return quoted.Contains(key) && observed.Contains(key);
        });
    }

    internal static bool Covered(string answer, IEnumerable<WorkClaim> claims)
    {
        var covered = new bool[answer.Length];
        foreach (var claim in claims)
        {
            int offset = 0;
            while (offset < answer.Length && claim.Claim.Length > 0)
            {
                int index = answer.IndexOf(claim.Claim, offset, StringComparison.Ordinal);
                if (index < 0)
                {
                    break;
                }
                Array.Fill(covered, true, index, claim.Claim.Length);
                offset = index + claim.Claim.Length;
            }
        }
        return _quantity.Matches(answer).All(match => covered.AsSpan(match.Index, match.Length).IndexOf(false) < 0);
    }

    private static HashSet<string> Values(string text) => _quantity.Matches(text).Select(match =>
        (match.Groups["sign"].Value + match.Groups["value"].Value).Replace(COMMA, POINT).Replace(MINUS, DASH)
        + SEPARATOR + match.Groups["prefix"].Value.ToLowerInvariant()
        + match.Groups["unit"].Value.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);

    private const char COMMA = ',';
    private const char POINT = '.';
    private const char MINUS = '−';
    private const char DASH = '-';
    private const char SEPARATOR = '|';
    private const string CURRENCY = @"(?:\p{Sc}|(?<!\w)(?:usd|eur|rub))";
    private const string PATTERN = @"(?:(?<sign>[-+−]?)(?<prefix>" + CURRENCY + @")[ \t\u00a0]*)?" +
        @"(?<value>[-+−]?\d+(?:[.,]\d+)?)(?:[ \t\u00a0]*(?<unit>%|\p{Sc}|" +
        @"(?:kg|g|mg|lb|km|cm|mm|m|ml|l|h|min|s|usd|eur|rub|кг|г|мг|км|см|мм|м|мл|л|ч|мин|сек|руб)\b))?";
    // NonBacktracking can skip interior matches in long, flattened PDF passages.
    private static readonly Regex _quantity = new(PATTERN, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));
}
