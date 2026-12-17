using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace SimpleAgent.Models.Documents;

/// <summary>A bounded, searchable snapshot of selectable PDF text in physical page order.</summary>
public sealed class PdfTextDocument
{
    /// <summary>Normalizes whitespace while preserving empty pages and the original page numbers.</summary>
    /// <param name="pages">The extracted text for each page, enumerated once.</param>
    public PdfTextDocument(IEnumerable<string> pages) : this(IndexPages(pages))
    {
        if (!HasText)
        {
            throw new InvalidDataException("The PDF contains no selectable text. Image-only scans require OCR.");
        }
    }

    private PdfTextDocument(ImmutableArray<string> pages)
    {
        _lines = pages;
        var candidates = pages.Index().Where(page => SignedHeader(page.Item)).Take(AMBIGUOUS).ToArray();
        CurrentSignedPage = candidates.Length == 1 ? candidates[0].Index + 1 : null;
        // LF and the search index's space each consume one UTF-16 code unit.
        _pages = [.. pages.Select(page => page.Replace(LINE_BREAK, SPACE))];
    }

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
            var lines = page.ReplaceLineEndings("\n").Split('\n').Select(LiteralPhrase.Normalize);
            snapshot.Add(string.Join(LINE_BREAK, lines.Where(line => line.Length > 0)));
        }

        return snapshot.ToImmutable();
    }

    private static bool SignedHeader(string page)
    {
        var heading = page.Split('\n', HEADER_LINES + 1).Take(HEADER_LINES);
        return heading.Any(line => _signed.IsMatch(line)) && !heading.Any(line => _obsolete.IsMatch(line));
    }

    /// <summary>Gets the unique page labelled current and signed, or null if absent or ambiguous.</summary>
    public int? CurrentSignedPage { get; }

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

        string content = _lines[page - 1];
        if (offset < 0 || offset > content.Length || LiteralPhrase.SplitsCharacter(content, offset))
        {
            throw new FormatException("Choose a valid character offset or use the previous next_offset.");
        }

        int stop = Math.Min(content.Length, offset + PAGE_EXCERPT_LENGTH);
        if (LiteralPhrase.SplitsCharacter(content, stop))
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
        ArgumentNullException.ThrowIfNull(query);
        var phrase = new LiteralPhrase(query);

        List<string> hits = [];
        int matched = 0;
        for (int index = 0; index < _pages.Length; index++)
        {
            string content = _pages[index];
            if (phrase.FindIn(content) is not { } match)
            {
                continue;
            }

            matched++;
            if (hits.Count < MAX_HITS)
            {
                hits.Add($"Page {index + 1} · offset={match.Offset}: {match.Text}");
            }
        }

        string header = $"Matched {matched} of {PageCount} pages · showing {hits.Count}";
        return string.Join(Environment.NewLine, hits.Prepend(header));
    }

    internal ImmutableArray<string> Pages => _pages;

    /// <summary>The maximum number of locally decoded pages.</summary>
    public const int MAX_PAGES = 32;
    private const int HEADER_LINES = 3;
    private const int AMBIGUOUS = 2;
    private const RegexOptions OPTIONS = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex _signed = new(
        @"^(?:(?:current[\s–—:/,-]+signed|signed[\s–—:/,-]+current)(?:\s+(?:version|revision|page))?" +
        @"|(?:текущая|актуальная)[\s–—:/,-]+подписанная(?:\s+(?:версия|страница))?)$",
        OPTIONS);
    private static readonly Regex _obsolete = new(
        @"\b(?:archived?|superseded|obsolete|withdrawn|архив\w*|устаревш\w*|отозван\w*)\b", OPTIONS);
    private const int MAX_LOCAL_CHARACTERS = 200_000;
    private const int PAGE_EXCERPT_LENGTH = 1200;
    private const int MAX_HITS = 3;
    private const char LINE_BREAK = '\n';
    private const char SPACE = ' ';
    private readonly ImmutableArray<string> _lines;
    private readonly ImmutableArray<string> _pages;
}
