namespace SimpleAgent.Models.Documents;

/// <summary>A bounded literal phrase for searching normalized text passages.</summary>
internal sealed class LiteralPhrase
{
    internal LiteralPhrase(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        Value = Normalize(query);
        if (Value.Length is 0 or > MAX_QUERY_LENGTH)
        {
            throw new FormatException($"Search for a phrase of 1 to {MAX_QUERY_LENGTH} characters.");
        }
    }

    internal (int Offset, string Text)? FindIn(string normalized)
    {
        int match = normalized.IndexOf(Value, StringComparison.OrdinalIgnoreCase);
        if (match < 0)
        {
            return null;
        }

        int start = Math.Max(0, match - LEADING_CONTEXT);
        int stop = Math.Min(normalized.Length, start + SNIPPET_LENGTH);
        if (SplitsCharacter(normalized, start))
        {
            start++;
        }

        if (SplitsCharacter(normalized, stop))
        {
            stop--;
        }

        return (start, normalized[start..stop]);
    }

    internal static string Normalize(string text) =>
        string.Join(WORD_SEPARATOR, text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    internal static bool SplitsCharacter(string text, int offset) =>
        offset > 0 && offset < text.Length && char.IsLowSurrogate(text[offset]);

    private string Value { get; }

    private const char WORD_SEPARATOR = ' ';
    private const int MAX_QUERY_LENGTH = 80;
    private const int LEADING_CONTEXT = 48;
    private const int SNIPPET_LENGTH = 180;
}
