using System.Text.RegularExpressions;

namespace SimpleAgent.Models.Tools;

/// <summary>Finds a compact passage that covers distinct words or numbers from the question.</summary>
public sealed class EvidenceQuery
{
    /// <summary>Indexes literal terms once for all candidate results.</summary>
    /// <param name="question">The original user question, independent of the draft answer.</param>
    public EvidenceQuery(string question) =>
        _terms = _words.Matches(question).Select(word => word.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns the strongest local overlap and the first matching character in that passage.</summary>
    /// <param name="text">An original tool result or a candidate section of it.</param>
    public (int Score, int Start) Locate(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var recent = new Queue<(int Index, string Term)>();
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        (int Score, int Start) best = default;
        foreach (var match in _words.EnumerateMatches(text))
        {
            string word = text.Substring(match.Index, match.Length);
            if (!_terms.Contains(word))
            {
                continue;
            }
            while (recent.TryPeek(out var oldest) && match.Index - oldest.Index >= PASSAGE_LENGTH)
            {
                recent.Dequeue();
                if (--counts[oldest.Term] == 0)
                {
                    counts.Remove(oldest.Term);
                }
            }
            recent.Enqueue((match.Index, word));
            counts[word] = counts.GetValueOrDefault(word) + 1;
            if (counts.Count > best.Score)
            {
                best = (counts.Count, recent.Peek().Index);
                if (best.Score == _terms.Count)
                {
                    break;
                }
            }
        }
        return best;
    }

    private const int PASSAGE_LENGTH = 256;
    private static readonly Regex _words = new(@"[\p{L}\p{N}]+", RegexOptions.NonBacktracking);
    private readonly HashSet<string> _terms;
}
