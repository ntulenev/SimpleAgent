using System.Collections.Immutable;
using SimpleAgent.Models.Documents;

namespace SealBot;

/// <summary>Checks literal quotations and flags competing values for the same named field.</summary>
internal static class LibraryEvidence
{
    internal static LibraryVerdict Check(IReadOnlyList<KnowledgePassage> passages, string reference, string quote)
    {
        ArgumentNullException.ThrowIfNull(passages);
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(quote);
        var excerpts = passages.Select(LibraryExcerpt.At).ToArray();
        var source = excerpts.FirstOrDefault(item => item.Reference == reference);
        if (source is null || string.IsNullOrWhiteSpace(quote)
            || !source.Passage.Text.Contains(quote, StringComparison.Ordinal))
        {
            return new(LibraryVerdict.MISSING, []);
        }

        var facts = Fields(source.Passage.Text)
            .Where(item => item.Line.Contains(quote, StringComparison.Ordinal)
                || quote.Contains(item.Line, StringComparison.Ordinal)).ToArray();
        if (facts.Length == 0)
        {
            return new(LibraryVerdict.MATCH, []);
        }
        var conflicts = excerpts.Where(item => Fields(item.Passage.Text).Any(candidate =>
            facts.Any(fact => fact.Key.Equals(candidate.Key, StringComparison.OrdinalIgnoreCase)
                && !fact.Value.Equals(candidate.Value, StringComparison.OrdinalIgnoreCase))))
            .Select(item => item.Reference).ToImmutableArray();
        return new(conflicts.IsEmpty ? LibraryVerdict.MATCH : LibraryVerdict.CONFLICT, conflicts);
    }

    private static IEnumerable<(string Line, string Key, string Value)> Fields(string text)
    {
        const string separators = ":=";
        const char newline = '\n';
        foreach (string raw in text.Split(newline))
        {
            string line = raw.Trim();
            int split = line.IndexOfAny(separators.ToCharArray());
            if (split > 0 && split < line.Length - 1)
            {
                yield return (line, line[..split].Trim(), line[(split + 1)..].Trim());
            }
        }
    }
}
