using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Publishes a complete research artifact to a new file without replacing an earlier report.</summary>
public static class ResearchDocument
{
    /// <summary>Writes a Markdown, Word or PDF report based on the destination extension.</summary>
    /// <param name="path">Path of a new output file.</param>
    /// <param name="paragraphs">Ordered headings and plain content blocks.</param>
    public static void Write(string path, IReadOnlyList<ReportParagraph> paragraphs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(paragraphs);
        string destination = Path.GetFullPath(path);
        string temporary = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName());
        using var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        try
        {
            switch (Path.GetExtension(destination).ToLowerInvariant())
            {
                case ".md":
                    Markdown(output, paragraphs);
                    break;
                case ".docx":
                    Word(output, paragraphs);
                    break;
                case ".pdf":
                    ResearchPdf.Write(output, paragraphs);
                    break;
                default:
                    throw new ArgumentException("Choose a Markdown, Word or PDF file.", nameof(path));
            }
            output.Dispose();
            File.Move(temporary, destination);
        }
        finally
        {
            output.Dispose();
            File.Delete(temporary);
        }
    }

    private static void Markdown(Stream output, IReadOnlyList<ReportParagraph> paragraphs)
    {
        using var writer = new StreamWriter(output, new UTF8Encoding(false));
        foreach (var block in paragraphs)
        {
            foreach (string line in Lines(block.Text))
            {
                // Render untrusted answer text literally, including HTML, links and image references.
                writer.WriteLine((block.Heading ? "## " : "    ") + EscapeTitle(line, block.Heading));
            }
            writer.WriteLine();
        }
    }

    private static string EscapeTitle(string text, bool heading)
    {
        if (!heading)
        {
            return text;
        }
        const string escape = "\\";
        return string.Concat(text.Select(c => char.IsAsciiLetterOrDigit(c) || !char.IsAscii(c) || char.IsWhiteSpace(c)
            ? c.ToString() : escape + c));
    }

    private static void Word(Stream output, IReadOnlyList<ReportParagraph> paragraphs)
    {
        using var file = WordprocessingDocument.Create(output, WordprocessingDocumentType.Document);
        var main = file.AddMainDocumentPart();
        var body = new Body();
        main.Document = new Document(body);
        foreach (var block in paragraphs)
        {
            foreach (string line in Lines(block.Text))
            {
                var run = new Run();
                if (block.Heading)
                {
                    run.Append(new RunProperties(new Bold(), new Color { Val = "185D69" },
                        new FontSize { Val = "30" }));
                }
                run.Append(new Text(line) { Space = SpaceProcessingModeValues.Preserve });
                body.Append(new Paragraph(run));
            }
        }
        main.Document.Save();
    }

    internal static IEnumerable<string> Lines(string text)
    {
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            const char tab = '\t';
            const char space = ' ';
            yield return line.Replace(tab, space);
        }
    }
}
