using System.Collections.Immutable;

namespace SimpleAgent.Models.Documents;

/// <summary>A bounded, searchable snapshot of the paragraphs and table rows in a Word document.</summary>
public sealed class WordTextDocument
{
    /// <summary>Collects the passages in document order within the local indexing limits.</summary>
    /// <param name="passages">The extracted body paragraphs and rows.</param>
    public WordTextDocument(IEnumerable<WordPassage> passages)
    {
        ArgumentNullException.ThrowIfNull(passages);
        var items = ImmutableArray.CreateBuilder<WordPassage>();
        int remaining = MAX_INDEX_CHARACTERS;
        foreach (var passage in passages)
        {
            ArgumentNullException.ThrowIfNull(passage);
            ArgumentException.ThrowIfNullOrWhiteSpace(passage.Location);
            ArgumentException.ThrowIfNullOrWhiteSpace(passage.Section);
            ArgumentException.ThrowIfNullOrWhiteSpace(passage.Text);
            long length = (long)passage.Text.Length + passage.Section.Length + passage.Location.Length;
            if (passage.Location.Length > MAX_LOCATION_LENGTH || length > remaining || items.Count >= MAX_PASSAGES)
            {
                throw new InvalidDataException("The DOCX exceeds the local passage or character limit.");
            }

            remaining -= (int)length;
            items.Add(passage with { Section = Normalize(passage.Section), Text = Normalize(passage.Text) });
        }

        if (items.Count == 0)
        {
            throw new InvalidDataException("The DOCX body has no searchable paragraphs or table rows.");
        }

        _passages = items.ToImmutable();
    }

    /// <summary>Returns one labeled excerpt matching a literal phrase in the passage or its heading.</summary>
    /// <param name="query">The phrase to locate, ignoring case and repeated whitespace.</param>
    /// <param name="occurrence">The one-based match in document order.</param>
    public string Find(string query, int occurrence)
    {
        ArgumentNullException.ThrowIfNull(query);
        string phrase = Normalize(query);
        if (phrase.Length is 0 or > MAX_QUERY_LENGTH || occurrence < 1)
        {
            throw new FormatException($"Use a phrase of 1 to {MAX_QUERY_LENGTH} characters and a positive occurrence.");
        }

        var matches = _passages.Where(p => p.Text.Contains(phrase, StringComparison.OrdinalIgnoreCase) ||
            p.Section.Contains(phrase, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0)
        {
            return "No matching DOCX passage. Try a shorter heading, phrase or row label.";
        }

        if (occurrence > matches.Length)
        {
            throw new FormatException($"Choose an occurrence from 1 to {matches.Length}.");
        }

        var match = matches[occurrence - 1];
        string section = Excerpt(match.Section, phrase, MAX_HEADING);
        string locator = $"Match {occurrence}/{matches.Length} · {match.Location} · {section}\n";
        return locator + Excerpt(match.Text, phrase, MAX_RESULT_CHARACTERS - locator.Length);
    }

    private static string Normalize(string text) =>
        string.Join(WORD_SEPARATOR, text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Excerpt(string text, string phrase, int limit)
    {
        if (text.Length <= limit)
        {
            return text;
        }

        int match = text.IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
        int start = Math.Clamp(match - LEADING_CONTEXT, 0, text.Length - limit);
        int end = start + limit;
        if (start > 0 && char.IsLowSurrogate(text[start]))
        {
            start++;
        }

        if (end < text.Length && char.IsLowSurrogate(text[end]))
        {
            end--;
        }

        return text[start..end];
    }

    /// <summary>Gets the total number of indexed body paragraphs and table rows.</summary>
    public int PassageCount => _passages.Length;
    private const char WORD_SEPARATOR = ' ';
    private const int MAX_RESULT_CHARACTERS = 1200;
    private const int MAX_INDEX_CHARACTERS = 200_000;
    private const int MAX_PASSAGES = 4096;
    private const int MAX_QUERY_LENGTH = 120;
    private const int MAX_LOCATION_LENGTH = 100;
    private const int MAX_HEADING = 180;
    private const int LEADING_CONTEXT = 48;
    private readonly ImmutableArray<WordPassage> _passages;
}
