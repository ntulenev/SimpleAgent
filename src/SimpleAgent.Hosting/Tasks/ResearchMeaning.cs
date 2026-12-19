using System.Text.RegularExpressions;

namespace SimpleAgent.Hosting;

/// <summary>Flags explicit reversals when both short statements identify a single comparison direction.</summary>
internal static class ResearchMeaning
{
    internal static bool Reversed(string claim, string quote)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(quote);
        if (claim == quote)
        {
            return false;
        }
        claim = _notIncluded.Replace(claim, EXCLUDED);
        quote = _notIncluded.Replace(quote, EXCLUDED);
        foreach (var (left, right) in _opposites)
        {
            int assertion = Direction(claim, left, right);
            if (assertion != 0 && Direction(quote, left, right) == -assertion)
            {
                return true;
            }
        }
        return false;
    }

    private static int Direction(string text, Regex left, Regex right) =>
        (left.IsMatch(text) ? 1 : 0) - (right.IsMatch(text) ? 1 : 0);

    private static Regex Terms(string alternatives) => new(@"\b(?:" + alternatives + @")\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private const string EXCLUDED = "excluded";
    private static readonly Regex _notIncluded = Terms("not included");
    private static readonly (Regex Left, Regex Right)[] _opposites =
    [
        (Terms("included"), Terms(EXCLUDED)),
        (Terms("permitted|allowed|authorized"), Terms("prohibited|forbidden|disallowed")),
        (Terms("monthly|per month|each month|ежемесячно|каждый месяц"),
            Terms("annual|annually|yearly|per year|ежегодно|в год")),
        (Terms("at most|up to|no more than|не более"), Terms("at least|no fewer than|не менее")),
        (Terms("optional|необязательно"), Terms("mandatory|compulsory|обязательно")),
        (Terms("increased|rose|grew|вырос"), Terms("decreased|fell|declined|снизился"))
    ];
}
