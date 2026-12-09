using System.IO.Compression;
using System.Text;
using System.Xml;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Reads the main Word document body locally and indexes paragraphs and table rows.</summary>
internal static class DocxReader
{
    internal static Attachment Load(Stream file, string name, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (file.Length is 0 or > MAX_BYTES)
        {
            throw new InvalidDataException("Choose a nonempty DOCX up to 2 MiB.");
        }

        try
        {
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true))
            {
                if (zip.Entries.Count > MAX_PARTS || zip.Entries.Sum(entry => entry.Length) > MAX_EXPANDED_BYTES)
                {
                    throw new InvalidDataException("The DOCX exceeds the expanded size or package entry limit.");
                }
            }

            file.Position = 0;
            var settings = new OpenSettings { MaxCharactersInPart = MAX_XML_CHARACTERS };
            using var package = WordprocessingDocument.Open(file, false, settings);
            var main = package.MainDocumentPart;
            if (package.DocumentType != WordprocessingDocumentType.Document || main?.Document?.Body is not { } body)
            {
                throw new InvalidDataException("Choose a DOCX with a Word document body.");
            }

            var styles = main.StyleDefinitionsPart?.Styles?.Elements<Style>()
                .Where(style => style.StyleId?.Value is not null).ToDictionary(style => style.StyleId!.Value!) ?? [];
            return Attachment.FromWord(name, new WordTextDocument(Passages(body, styles, token)));
        }
        catch (Exception ex) when (ex is OpenXmlPackageException or XmlException or FileFormatException
            or ArgumentException or InvalidOperationException or NotSupportedException or OverflowException)
        {
            throw new InvalidDataException("Unable to read the DOCX package.", ex);
        }
    }

    private static IEnumerable<WordPassage> Passages(Body body, Dictionary<string, Style> styles, CancellationToken token)
    {
        string heading = "Document body";
        int paragraphNumber = 0;
        var tables = new Dictionary<Table, TableIndex>();
        foreach (var block in body.Descendants().Where(n => n is Paragraph or Table or TableRow))
        {
            token.ThrowIfCancellationRequested();
            if (block.Ancestors<Paragraph>().Any())
            {
                continue;
            }

            if (block is Table table)
            {
                tables.Add(table, new TableIndex(tables.Count + 1));
            }
            else if (block is TableRow row && row.Ancestors<Table>().FirstOrDefault() is { } parent &&
                tables.TryGetValue(parent, out var index))
            {
                if (index.ReadRow(row, heading) is { } passage)
                {
                    yield return passage;
                }
            }
            else if (block is Paragraph paragraph && !paragraph.Ancestors<Table>().Any())
            {
                paragraphNumber++;
                string text = ParagraphText(paragraph);
                if (text.Length == 0)
                {
                    continue;
                }

                if (IsHeading(paragraph, styles))
                {
                    heading = text;
                    continue;
                }

                yield return new WordPassage(heading, $"Paragraph {paragraphNumber}", text);
            }
        }
    }

    private static string ParagraphText(Paragraph paragraph)
    {
        var builder = new StringBuilder();
        foreach (var run in paragraph.Descendants<Run>())
        {
            if (run.Ancestors<Paragraph>().First() != paragraph || run.Ancestors<DeletedRun>().Any() ||
                run.Ancestors<MoveFromRun>().Any() ||
                (run.RunProperties?.Vanish is { } hidden && hidden.Val?.Value != false))
            {
                continue;
            }

            foreach (var item in run.ChildElements)
            {
                if (item is Text text)
                {
                    builder.Append(text.Text);
                }
                else if (item is TabChar or Break or CarriageReturn)
                {
                    builder.Append(WORD_SEPARATOR);
                }
            }
        }

        return string.Join(WORD_SEPARATOR, builder.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static bool IsHeading(Paragraph paragraph, Dictionary<string, Style> styles)
    {
        if (paragraph.ParagraphProperties?.OutlineLevel?.Val?.Value is int level)
        {
            return level is >= 0 and < BODY_OUTLINE_LEVEL;
        }

        string? id = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
        var visited = new HashSet<string>();
        while (id is not null && visited.Add(id))
        {
            styles.TryGetValue(id, out var style);
            if (style?.StyleParagraphProperties?.GetFirstChild<OutlineLevel>()?.Val?.Value is int inherited)
            {
                return inherited is >= 0 and < BODY_OUTLINE_LEVEL;
            }

            if (HeadingName(id) || HeadingName(style?.StyleName?.Val?.Value))
            {
                return true;
            }

            id = style?.BasedOn?.Val?.Value;
        }

        return false;
    }

    private static bool HeadingName(string? name)
    {
        const string prefix = "Heading";
        return name?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true &&
            int.TryParse(name.AsSpan(prefix.Length), out int number) && number is >= 1 and <= BODY_OUTLINE_LEVEL;
    }

    /// <summary>Keeps the column labels and current row number of a single Word table.</summary>
    private sealed class TableIndex
    {
        internal TableIndex(int number) => _number = number;

        internal WordPassage? ReadRow(TableRow row, string heading)
        {
            _rowNumber++;
            var cells = row.Descendants<TableCell>().Where(c => c.Ancestors<TableRow>().First() == row).ToArray();
            string[] values = cells.Select(c => string.Join(" ", c.Descendants<Paragraph>()
                .Where(p => p.Ancestors<TableCell>().First() == c && !p.Ancestors<Paragraph>().Any())
                .Select(ParagraphText).Where(s => s.Length > 0))).ToArray();
            bool regular = cells.All(c => c.TableCellProperties?.GridSpan is null &&
                c.TableCellProperties?.VerticalMerge is null && c.TableCellProperties?.HorizontalMerge is null) &&
                row.TableRowProperties?.ChildElements.Any(p => p is GridBefore or GridAfter) != true;
            if (_rowNumber == 1 && regular && values.All(v => v.Length > 0) && values.Distinct().Count() == values.Length)
            {
                _labels = values;
            }

            if (values.All(v => v.Length == 0))
            {
                return null;
            }

            var entries = _rowNumber > 1 && regular && _labels.Length == values.Length
                ? values.Select((value, i) => $"{_labels[i]} = {value}") : values;
            return new WordPassage(heading, $"Table {_number}, row {_rowNumber}", string.Join(" | ", entries));
        }

        private readonly int _number;
        private int _rowNumber;
        private string[] _labels = [];
    }

    private const char WORD_SEPARATOR = ' ';
    private const int BODY_OUTLINE_LEVEL = 9;
    private const int MAX_BYTES = 2 * 1024 * 1024;
    private const int MAX_EXPANDED_BYTES = 16 * 1024 * 1024;
    private const int MAX_XML_CHARACTERS = 4 * 1024 * 1024;
    private const int MAX_PARTS = 512;
}
