using System.Collections.Immutable;
using System.Text.Json;
using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Fuses ranked lists, rewards query coverage and fits diverse excerpts into a prompt allowance.</summary>
internal static class LibraryRanking
{
    internal static ImmutableArray<IndexedPassage> Select(string question, IReadOnlyList<IndexedPassage> lexical,
        IReadOnlyList<IndexedPassage> semantic, int? window, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var terms = LibraryDatabase.Terms(question);
        var scores = new Dictionary<long, double>();
        Add(lexical);
        Add(semantic);
        int limit = Math.Min(MAX_TOKENS, (window ?? DEFAULT_WINDOW) / WINDOW_SHARE);
        var ranked = lexical.Concat(semantic).DistinctBy(row => row.Id)
            .OrderByDescending(row => scores[row.Id] + Coverage(row.Passage.Text, terms))
            .ThenBy(row => row.Id).ToArray();
        var selected = new List<IndexedPassage>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var diverse = ranked.DistinctBy(row => row.Path);
        foreach (var row in diverse.Concat(ranked))
        {
            token.ThrowIfCancellationRequested();
            if (selected.Count == MAX_PASSAGES)
            {
                break;
            }
            var body = row.Passage.Text.Trim();
            if (seen.Contains(body))
            {
                continue;
            }
            var candidate = row;
            if (selected.Count == 0)
            {
                candidate = FitFirst(row, terms, limit);
            }
            var json = JsonSerializer.Serialize(selected.Append(candidate).Select(item => item.Passage));
            if (AgentHost.EstimateTextTokens(json) > limit)
            {
                continue;
            }
            selected.Add(candidate);
            seen.Add(body);
        }
        return [.. selected];

        void Add(IReadOnlyList<IndexedPassage> matches)
        {
            for (int i = 0; i < matches.Count; i++)
            {
                long id = matches[i].Id;
                scores[id] = scores.GetValueOrDefault(id) + RANK_WEIGHT / (RANK_WEIGHT + i);
            }
        }
    }

    private static IndexedPassage FitFirst(IndexedPassage row, string[] terms, int limit)
    {
        var passage = row.Passage;
        string text = passage.Text;
        int position = terms.Select(term => text.IndexOf(term, StringComparison.OrdinalIgnoreCase))
            .Where(index => index >= 0).DefaultIfEmpty(0).Min();
        int length = text.Length;
        while (length > MIN_EXCERPT &&
            AgentHost.EstimateTextTokens(JsonSerializer.Serialize(new[] { passage })) > limit)
        {
            length /= SHRINK_FACTOR;
            int start = Math.Clamp(position - length / SHRINK_FACTOR, 0, text.Length - length);
            if (start > 0 && char.IsLowSurrogate(text[start]))
            {
                start--;
            }
            if (char.IsHighSurrogate(text[start + length - 1]))
            {
                length--;
            }
            passage = row.Passage.Slice(start, length);
        }
        return row with { Passage = passage };
    }

    private static double Coverage(string text, string[] terms) => terms.Length == 0 ? 0
        : (double)terms.Count(term => text.Contains(term, StringComparison.OrdinalIgnoreCase)) / terms.Length;

    private const int SHRINK_FACTOR = 2;
    private const int MIN_EXCERPT = 32;
    private const int MAX_PASSAGES = 8;
    private const int MAX_TOKENS = 2048;
    private const int DEFAULT_WINDOW = 32768;
    private const int WINDOW_SHARE = 8;
    private const double RANK_WEIGHT = 16;
}
