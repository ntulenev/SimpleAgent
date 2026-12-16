using System.Collections.Immutable;

namespace SimpleAgent.Models.Documents;

/// <summary>Collects literal matches across the already opened text and PDF snapshots in one turn.</summary>
public sealed class EvidenceSearchResult
{
    private EvidenceSearchResult(int searched, int matching, int locations, ImmutableArray<EvidenceHit> hits)
    {
        Hits = hits;
        Summary = $"{locations} matching locations in {matching}/{searched} sources · showing {hits.Length}";
    }

    internal static EvidenceSearchResult Find(string query, IEnumerable<(DocumentHandle Handle,
        Attachment File)> sources,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var phrase = new LiteralPhrase(query);
        List<List<EvidenceHit>> groups = [];
        int searched = 0, matched = 0;
        foreach (var (handle, file) in sources)
        {
            searched++;
            List<EvidenceHit> hits = [];
            int number = 0;
            foreach (string passage in Passages(file))
            {
                token.ThrowIfCancellationRequested();
                number++;
                if (phrase.FindIn(passage) is { } match)
                {
                    matched++;
                    if (hits.Count < MAX_HITS)
                    {
                        hits.Add(new EvidenceHit(handle, file, number, match.Text));
                    }
                }
            }

            if (hits.Count > 0)
            {
                groups.Add(hits);
            }
        }

        if (searched == 0)
        {
            throw new FormatException("Open a TXT, Markdown or text PDF before searching for evidence.");
        }

        // Give each matching file one citation before taking another from the same file.
        var selected = Enumerable.Range(0, MAX_HITS)
            .SelectMany(rank => groups.Where(group => group.Count > rank).Select(group => group[rank])).Take(MAX_HITS);
        return new EvidenceSearchResult(searched, groups.Count, matched, [.. selected]);
    }

    private static IEnumerable<string> Passages(Attachment file)
    {
        if (file.Pdf is { } pdf)
        {
            return pdf.Pages;
        }

        return Lines(file.Content);
    }

    private static IEnumerable<string> Lines(string text)
    {
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            yield return LiteralPhrase.Normalize(line);
        }
    }

    /// <summary>Gets the returned citations in source-balanced order.</summary>
    public ImmutableArray<EvidenceHit> Hits { get; }
    /// <summary>Gets the match counts before and after the output cap.</summary>
    public string Summary { get; }
    internal string Output => string.Join("\n", Hits.Select(hit => hit.Passage).Prepend(Summary));
    internal int PdfCharacters => Hits.Any(hit => hit.IsPage) ? Summary.Length +
        Hits.Where(hit => hit.IsPage).Sum(hit => 1 + hit.Passage.Length) : 0;

    private const int MAX_HITS = 5;
}
