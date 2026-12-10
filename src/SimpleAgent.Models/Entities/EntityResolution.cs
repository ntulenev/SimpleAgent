using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace SimpleAgent.Models.Entities;

/// <summary>Resolves an English name against the bounded Wikidata candidates actually returned.</summary>
public sealed class EntityResolution
{
    private EntityResolution(EntityItem? selected, IEnumerable<(string Label, string Value)> rows)
    {
        Selected = selected;
        Rows = [.. rows];
        Output = string.Join("\n", Rows.Select(row => $"{row.Label}: {row.Value}"));
    }

    /// <summary>Separates the trace's optional parenthesized Q-ID from the name used for search.</summary>
    /// <param name="query">The original entity argument.</param>
    public static string SearchName(string query)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var display = _display.Match(query.Trim());
        return display.Success ? display.Groups["name"].Value : query;
    }

    /// <summary>Matches a complete label and any supplied type or year without using search rank.</summary>
    /// <param name="query">The original name with optional disambiguating terms.</param>
    /// <param name="search">The candidate search result.</param>
    public static EntityResolution Match(string query, EntityLookupResult search)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        ArgumentNullException.ThrowIfNull(search);
        var display = _display.Match(query.Trim());
        string[] words = Words(display.Success ? display.Groups["name"].Value : query);
        var choicesById = display.Success ? search.Choices.Where(item => item.Id.Value == display.Groups["id"].Value)
            : search.Choices.AsEnumerable();
        var matches = choicesById.Select(item => (Item: item, Match: Compare(words, item)))
            .Where(hit => hit.Match != Agreement.Excluded).ToArray();
        if (matches is [{ Match: Agreement.Confirmed } hit])
        {
            var item = hit.Item;
            return new(item, [("Resolved", Describe(item))]);
        }

        var choices = matches.Length == 0 ? search.Choices : [.. matches.Select(hit => hit.Item)];
        string question = "Could you specify the entity's full name, type, year or Wikidata Q-ID?";
        if (matches.Length > 1)
        {
            var alternatives = choices.Select(item => item.EnglishTitle is { } title && title != item.Label
                ? title : item.Details);
            question = $"Which item did you mean — {string.Join(" or ", alternatives)}?";
        }

        var rows = choices.Select(item => ("Candidate", Describe(item))).Append(("Clarify", question));
        return new(null, rows);
    }

    private static string Describe(EntityItem item) =>
        item.EnglishTitle is { } title && title != item.Label ? $"{item.Display} · {title}" : item.Details;

    private static Agreement Compare(string[] query, EntityItem item)
    {
        var title = _article.Match(item.EnglishTitle ?? string.Empty);
        string[] name = Words(item.Label);
        int start = FindName(query, name);
        if (start < 0 && title.Success)
        {
            name = Words(title.Groups["name"].Value);
            start = FindName(query, name);
        }

        if (start < 0)
        {
            return Agreement.Excluded;
        }

        var qualifiers = query.Take(start).Concat(query.Skip(start + name.Length)).Select(Canonical).ToArray();
        if (qualifiers.Length == 0)
        {
            return Agreement.Confirmed;
        }

        if (qualifiers.Any(term => !IsYear(term) && !_types.Contains(term)))
        {
            return Agreement.Excluded;
        }

        var facts = Words(title.Groups["qualifier"].Value).Select(Canonical).ToHashSet(StringComparer.Ordinal);
        // The article disambiguates the item. Use its description only for missing type or year.
        var subject = _subject.Match(item.Description);
        if (subject.Success && !facts.Overlaps(_types))
        {
            facts.Add(Canonical(subject.Groups["kind"].Value.ToLowerInvariant()));
        }

        if (subject.Groups["year"].Success && !facts.Any(IsYear))
        {
            facts.Add(subject.Groups["year"].Value);
        }

        bool unknown = false;
        foreach (string term in qualifiers)
        {
            if (facts.Contains(term))
            {
                continue;
            }

            if (IsYear(term) ? facts.Any(IsYear) : facts.Overlaps(_types))
            {
                return Agreement.Excluded;
            }

            unknown = true;
        }

        return unknown ? Agreement.Possible : Agreement.Confirmed;
    }

    private static int FindName(string[] query, string[] name)
    {
        if (name.Length > 0)
        {
            for (int i = 0; i <= query.Length - name.Length; i++)
            {
                if (query.AsSpan(i, name.Length).SequenceEqual(name))
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static string[] Words(string value) =>
        _word.Matches(value.ToLowerInvariant()).Select(match => match.Value).ToArray();

    private static bool IsYear(string word) =>
        word.Length == YEAR_LENGTH && word.All(char.IsAsciiDigit);

    private static string Canonical(string word) => word == "movie" ? "film" : word;

    /// <summary>Gets the unique confirmed candidate, or null when the user must disambiguate.</summary>
    public EntityItem? Selected { get; }
    /// <summary>Gets the decision and any alternatives for the inspector.</summary>
    public ImmutableArray<(string Label, string Value)> Rows { get; }
    /// <summary>Gets the same decision in model-readable form.</summary>
    public string Output { get; }

    /// <summary>Agreement between the supplied name and observed disambiguating metadata.</summary>
    private enum Agreement { Excluded, Possible, Confirmed }

    private const int YEAR_LENGTH = 4;
    private const RegexOptions OPTIONS = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
    private static readonly Regex _word = new(@"[\p{L}\p{M}\p{Nd}+#&]+", OPTIONS);
    private static readonly Regex _display = new(@"^(?<name>.+?)\s+\((?<id>Q[1-9][0-9]*)\)$", OPTIONS);
    private static readonly Regex _article = new(@"^(?<name>.+) \((?<qualifier>[^()]+)\)$", OPTIONS);
    private static readonly HashSet<string> _types =
        ["film", "novel", "book", "album", "song", "single", "series", "game", "soundtrack", "play", "opera"];
    private static readonly Regex _subject = new(@"^(?:(?<year>[0-9]{4})\s+)?(?:(?<kind>soundtrack)\s+album\b|" +
        @"(?<kind>" + string.Join("|", _types.Append("movie")) + @")(?:$|\s+(?:by|about|for|from|of|directed|" +
        @"written|published|released)\b))", OPTIONS | RegexOptions.IgnoreCase);
}
