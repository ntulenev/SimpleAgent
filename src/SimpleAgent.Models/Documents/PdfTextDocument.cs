using System.Collections.Immutable;

namespace SimpleAgent.Models.Documents;

/// <summary>A bounded, searchable snapshot of selectable PDF text in physical page order.</summary>
public sealed class PdfTextDocument
{
    /// <summary>Normalizes whitespace while preserving empty pages and the original page numbers.</summary>
    /// <param name="pages">The extracted text for each page, enumerated once.</param>
    public PdfTextDocument(IEnumerable<string> pages)
    {
        _pages = IndexPages(pages);
        if (!HasText)
        {
            throw new InvalidDataException("The PDF contains no selectable text. Image-only scans require OCR.");
        }
    }

    private PdfTextDocument(ImmutableArray<string> pages) => _pages = pages;

    /// <summary>Builds a text index when a local PDF contains selectable text.</summary>
    /// <param name="pages">The extracted text for each physical page.</param>
    public static PdfTextDocument? FromScannablePages(IEnumerable<string> pages)
    {
        var index = new PdfTextDocument(IndexPages(pages));
        return index.HasText ? index : null;
    }

    private static ImmutableArray<string> IndexPages(IEnumerable<string> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var snapshot = ImmutableArray.CreateBuilder<string>();
        int remaining = MAX_LOCAL_CHARACTERS;
        foreach (string page in pages)
        {
            ArgumentNullException.ThrowIfNull(page);
            if (snapshot.Count >= MAX_PAGES || page.Length > remaining)
            {
                throw new InvalidDataException("A PDF may contain up to 32 pages and 200,000 extracted characters.");
            }

            remaining -= page.Length;
            snapshot.Add(Normalize(page));
        }

        return snapshot.ToImmutable();
    }

    private bool HasText => _pages.Any(page => page.Length > 0);

    /// <summary>Gets whether at least one physical page has no selectable text.</summary>
    public bool HasEmptyPages => _pages.Any(page => page.Length == 0);

    /// <summary>Gets the number of physical pages, including pages without selectable text.</summary>
    public int PageCount => _pages.Length;

    /// <summary>Returns a labeled passage and a continuation offset for a longer page.</summary>
    /// <param name="page">The one-based physical page number.</param>
    /// <param name="offset">The zero-based character offset in the normalized page.</param>
    public string ReadPage(int page, int offset)
    {
        if (page < 1 || page > PageCount)
        {
            throw new FormatException($"Choose a page from 1 to {PageCount}.");
        }

        string content = _pages[page - 1];
        if (offset < 0 || offset > content.Length || SplitsCharacter(content, offset))
        {
            throw new FormatException("Choose a valid character offset or use the previous next_offset.");
        }

        int stop = Math.Min(content.Length, offset + PAGE_EXCERPT_LENGTH);
        if (SplitsCharacter(content, stop))
        {
            stop--;
        }

        string next = stop < content.Length ? $"next_offset={stop}" : "end of page";
        return $"Page {page}/{PageCount} · offset={offset} · {next}\n{content[offset..stop]}";
    }

    /// <summary>Finds the first occurrence per page and returns bounded context from up to three pages.</summary>
    /// <param name="query">The literal phrase, matched without case or whitespace differences.</param>
    public string Search(string query)
    {
        string phrase = Normalize(query);
        if (phrase.Length is 0 or > MAX_QUERY_LENGTH)
        {
            throw new FormatException($"Search for a phrase of 1 to {MAX_QUERY_LENGTH} characters.");
        }

        List<string> hits = [];
        int matched = 0;
        for (int index = 0; index < _pages.Length; index++)
        {
            string content = _pages[index];
            int match = content.IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
            if (match < 0)
            {
                continue;
            }

            matched++;
            if (hits.Count < MAX_HITS)
            {
                int start = Math.Max(0, match - LEADING_CONTEXT);
                int stop = Math.Min(content.Length, start + SNIPPET_LENGTH);
                if (SplitsCharacter(content, start))
                {
                    start++;
                }

                if (SplitsCharacter(content, stop))
                {
                    stop--;
                }

                hits.Add($"Page {index + 1} · offset={start}: {content[start..stop]}");
            }
        }

        string header = $"Matched {matched} of {PageCount} pages · showing {hits.Count}";
        return string.Join(Environment.NewLine, hits.Prepend(header));
    }

    private static bool SplitsCharacter(string text, int offset) =>
        offset > 0 && offset < text.Length && char.IsLowSurrogate(text[offset]);

    private static string Normalize(string text) =>
        string.Join(WORD_SEPARATOR, text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The maximum number of locally decoded pages.</summary>
    public const int MAX_PAGES = 32;
    private const char WORD_SEPARATOR = ' ';
    private const int MAX_LOCAL_CHARACTERS = 200_000;
    private const int PAGE_EXCERPT_LENGTH = 1200;
    private const int MAX_QUERY_LENGTH = 80;
    private const int MAX_HITS = 3;
    private const int LEADING_CONTEXT = 48;
    private const int SNIPPET_LENGTH = 180;
    private readonly ImmutableArray<string> _pages;
}
