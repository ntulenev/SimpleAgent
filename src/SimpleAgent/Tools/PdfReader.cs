using SimpleAgent.Models.Documents;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;

namespace SimpleAgent.Tools;

/// <summary>Extracts bounded selectable PDF text locally before a model request can begin.</summary>
internal static class PdfReader
{
    internal static async Task<Attachment> LoadAsync(FileStream file, string name, CancellationToken token)
    {
        if (file.Length is 0 or > MAX_BYTES)
        {
            throw new InvalidDataException("Choose a nonempty PDF up to 2 MiB.");
        }

        byte[] source = new byte[(int)file.Length];
        await file.ReadExactlyAsync(source, token);
        try
        {
            using var document = PdfDocument.Open(source);
            if (document.IsEncrypted)
            {
                throw new InvalidDataException("Choose an unencrypted PDF with selectable text.");
            }

            if (document.NumberOfPages > PdfTextDocument.MAX_PAGES)
            {
                throw new InvalidDataException($"Choose a PDF with at most {PdfTextDocument.MAX_PAGES} pages.");
            }

            return Attachment.FromPdf(name, new PdfTextDocument(ReadPages(document, token)));
        }
        catch (PdfDocumentEncryptedException ex)
        {
            throw new InvalidDataException("Choose an unencrypted PDF with selectable text.", ex);
        }
        catch (Exception ex) when (ex is PdfDocumentFormatException or FormatException or ArgumentException
            or InvalidOperationException or NotSupportedException)
        {
            throw new InvalidDataException("Unable to extract text from the PDF.", ex);
        }
    }

    private static IEnumerable<string> ReadPages(PdfDocument document, CancellationToken token)
    {
        for (int page = 1; page <= document.NumberOfPages; page++)
        {
            token.ThrowIfCancellationRequested();
            yield return ContentOrderTextExtractor.GetText(document.GetPage(page));
        }
    }

    private const int MAX_BYTES = 2 * 1024 * 1024;
}
