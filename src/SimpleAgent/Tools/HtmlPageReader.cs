using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Extracts one matching static HTML passage with its heading, table labels and usable links.</summary>
internal static class HtmlPageReader
{
    internal static void ValidateFind(string find)
    {
        if (string.IsNullOrWhiteSpace(find) || find.Length > MAX_QUERY)
        {
            throw new FormatException($"Choose a phrase between 1 and {MAX_QUERY} characters.");
        }
    }

    internal static async Task<WebPageExcerpt> ReadAsync(Uri url, HttpContent content, string find,
        CancellationToken token, bool includeLinks = true)
    {
        var type = content.Headers.ContentType;
        if (type?.MediaType?.ToLowerInvariant() is not ("text/html" or "application/xhtml+xml"))
        {
            throw new InvalidDataException("Expected a static HTML page. Use open_document for PDFs and spreadsheets.");
        }

        using var body = await WebDocumentReader.ReadBodyAsync(content, MAX_BYTES, token);
        var parser = new HtmlParser();
        string? charset = type.CharSet?.Trim('"');
        using var document = string.IsNullOrWhiteSpace(charset) ? await parser.ParseDocumentAsync(body, token) :
            await parser.ParseDocumentAsync(await DecodeAsync(body, charset, token), token);
        var root = document.Body ?? throw new InvalidDataException("No HTML body was found.");
        foreach (var hidden in root.QuerySelectorAll("script,style,template,noscript,[hidden],[aria-hidden=true]"))
        {
            hidden.Remove();
        }

        foreach (var lineBreak in root.QuerySelectorAll("br"))
        {
            lineBreak.Replace(document.CreateTextNode("\n"));
        }

        string title = Clip(Normalize(document.Title ?? string.Empty), MAX_HEADING);
        Uri baseUrl = Uri.TryCreate(url, document.QuerySelector("base[href]")?.GetAttribute("href"), out var resolved)
            ? resolved : url;
        return Find(root, Normalize(find), url, baseUrl, title, token, includeLinks);
    }

    private static async Task<string> DecodeAsync(Stream body, string charset, CancellationToken token)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Encoding.GetEncoding(charset);
        using var reader = new StreamReader(body, encoding, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(token);
    }

    private static WebPageExcerpt Find(IElement root, string query, Uri source, Uri baseUrl, string title,
        CancellationToken token, bool includeLinks)
    {
        string heading = title;
        string selectedHeading = title;
        IElement? selected = null;
        int best = 0;
        foreach (var element in root.QuerySelectorAll("*").Prepend(root))
        {
            token.ThrowIfCancellationRequested();
            string tag = element.LocalName;
            if (tag is "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
            {
                heading = Clip(Normalize(element.TextContent), MAX_HEADING);
                continue;
            }

            bool row = tag == "tr";
            bool link = tag == "a" && element.HasAttribute("href");
            bool passage = tag is "p" or "dt" or "dd" or "pre" or "label" or "li" ||
                (tag is "div" or "section" or "article" or "body" &&
                    element.ChildNodes.OfType<IText>().Any(node => !string.IsNullOrWhiteSpace(node.Data)) &&
                    element.Children.All(child => child.LocalName is "span" or "a" or "em" or "b" or "strong"
                        or "i" or "br"));
            if (!row && !link && !passage && (element.ChildElementCount != 0 || tag is "td" or "th"))
            {
                continue;
            }

            string[] cellText = row ? Cells(element).Select(c => Normalize(c.TextContent)).ToArray() : [];
            string text = row ? string.Join(" ", cellText) : VisibleLabel(element);
            if (text.Length == 0)
            {
                continue;
            }

            bool exact = text.Equals(query, StringComparison.OrdinalIgnoreCase) ||
                cellText.Contains(query, StringComparer.OrdinalIgnoreCase) ||
                (passage && element.TextContent.Split('\n', StringSplitOptions.TrimEntries)
                    .Contains(query, StringComparer.OrdinalIgnoreCase));
            int score = Score(text, query, heading, exact, row || link, link ? element.GetAttribute("href") : null);
            if (score > best)
            {
                selected = element;
                selectedHeading = heading;
                best = score;
            }
        }

        if (selected is null)
        {
            throw new InvalidDataException("No matching static page text or link. Try a shorter visible phrase.");
        }

        selected = selected.Closest("tr") ??
            selected.Closest("a[href],p,dt,dd,li,label,pre,div,section,article") ?? selected;
        string evidence = selected.LocalName switch
        {
            "tr" => FormatRow(selected),
            "dt" when selected.NextElementSibling is { LocalName: "dd" } value =>
                Normalize(selected.TextContent + " " + value.TextContent),
            _ => VisibleLabel(selected)
        };
        string excerpt = $"{selectedHeading}\n{Passage(evidence, query)}".TrimStart();
        var citation = new SourceCitation(title.Length > 0 ? title : source.Host, source.AbsoluteUri);
        if (!includeLinks)
        {
            return new WebPageExcerpt(citation, excerpt);
        }

        foreach (var anchor in selected.QuerySelectorAll("a[href]").Prepend(selected).Where(e => e.LocalName == "a"))
        {
            if (Uri.TryCreate(baseUrl, anchor.GetAttribute("href"), out var target) &&
                target.Scheme == Uri.UriSchemeHttps && target.UserInfo.Length == 0)
            {
                string line = $"\nLink: {target.AbsoluteUri}";
                if (line.Length <= WebPageExcerpt.MAX_CHARACTERS - excerpt.Length)
                {
                    excerpt += line;
                }
            }
        }

        return new WebPageExcerpt(citation, excerpt);
    }

    private static string VisibleLabel(IElement element)
    {
        string text = Normalize(element.TextContent);
        if (text.Length > 0 || element.LocalName != "a")
        {
            return text;
        }

        return Normalize(element.GetAttribute("aria-label") ?? element.QuerySelector("img[alt]")?.GetAttribute("alt")
            ?? element.GetAttribute("title") ?? element.GetAttribute("href") ?? string.Empty);
    }

    private static int Score(string text, string query, string heading, bool exact, bool structured, string? href)
    {
        const int exactMatch = 8, partialMatch = 4, headingMatch = 1, structureBonus = 2;
        bool partial = text.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            href?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
        int score = exact ? exactMatch : partial ? partialMatch :
            heading.Contains(query, StringComparison.OrdinalIgnoreCase) ? headingMatch : 0;
        return score > 0 && structured ? score + structureBonus : score;
    }

    private static string FormatRow(IElement row)
    {
        var cells = Cells(row);
        var table = row.Closest("table");
        var first = table?.QuerySelector("tr");
        var headers = first is null ? [] : Cells(first);
        bool simple = first != row && headers.Length == cells.Length && headers.All(cell => cell.LocalName == "th")
            && table?.QuerySelector("[colspan],[rowspan]") is null;
        return string.Join(" | ", cells.Select((cell, index) => simple
            ? $"{Normalize(headers[index].TextContent)} = {Normalize(cell.TextContent)}"
            : Normalize(cell.TextContent)));
    }

    private static IElement[] Cells(IElement row) => row.Children.Where(c => c.LocalName is "td" or "th").ToArray();

    private static string Passage(string text, string query)
    {
        if (text.Length <= MAX_PASSAGE)
        {
            return text;
        }

        int match = text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        int start = Math.Clamp(match - MAX_PASSAGE / 2, 0, text.Length - MAX_PASSAGE);
        return (start > 0 ? "…" : "") + text.Substring(start, MAX_PASSAGE) +
            (start + MAX_PASSAGE < text.Length ? "…" : "");
    }

    private static string Normalize(string value) => _whitespace.Replace(value, " ").Trim();
    private static string Clip(string value, int limit) => value.Length > limit ? value[..limit] : value;

    internal const int MAX_BYTES = 512 * 1024;
    private const int MAX_QUERY = 120;
    private const int MAX_HEADING = 128;
    private const int MAX_PASSAGE = 800;
    private static readonly Regex _whitespace = new(@"\s+", RegexOptions.NonBacktracking);
}
