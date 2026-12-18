using System.Text.RegularExpressions;

namespace SimpleAgent.Hosting;

/// <summary>Shares the bounded local ranking between user searches and prompt recall.</summary>
internal static class MemoryRanking
{
    internal static IReadOnlyList<MemoryNote> Rank(string question, IEnumerable<MemoryNote> notes,
        IReadOnlyDictionary<long, float>? matches = null)
    {
        var words = Terms(question);
        return notes.Select(note => (note, score: Terms(note.Text).Count(words.Contains)
                + (matches?.GetValueOrDefault(note.Id) ?? 0)))
            .Where(item => item.score > 0)
            .OrderByDescending(item => item.score)
            .ThenByDescending(item => item.note.Id)
            .Take(RECALL_LIMIT)
            .Select(item => item.note).ToArray();
    }

    private static HashSet<string> Terms(string text) => _terms.Matches(text).Select(m => m.Value)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private const int RECALL_LIMIT = 4;
    private static readonly Regex _terms = new(@"[\p{L}\p{N}]{3,}", RegexOptions.NonBacktracking);
}
