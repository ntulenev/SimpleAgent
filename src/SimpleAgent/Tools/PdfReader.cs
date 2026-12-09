using SimpleAgent.Models.Documents;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;

namespace SimpleAgent.Tools;

/// <summary>Extracts bounded selectable PDF text locally before a model request can begin.</summary>
internal static class PdfReader
{
    internal static async Task<Attachment> LoadAsync(Stream file, string name, CancellationToken token,
        bool allowLocalOcr = false)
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
                throw new InvalidDataException("Choose an unencrypted PDF.");
            }

            if (document.NumberOfPages > PdfTextDocument.MAX_PAGES)
            {
                throw new InvalidDataException($"Choose a PDF with at most {PdfTextDocument.MAX_PAGES} pages.");
            }

            bool containsImages = false, containsPaths = false;
            IEnumerable<string> ReadPages()
            {
                for (int page = 1; page <= document.NumberOfPages; page++)
                {
                    token.ThrowIfCancellationRequested();
                    var physicalPage = document.GetPage(page);
                    containsImages |= allowLocalOcr && physicalPage.NumberOfImages > 0;
                    containsPaths |= allowLocalOcr && physicalPage.Paths.Count > 0;
                    yield return ContentOrderTextExtractor.GetText(physicalPage);
                }
            }

            var pages = ReadPages();
            if (!allowLocalOcr)
            {
                return Attachment.FromPdf(name, new PdfTextDocument(pages));
            }

            var text = PdfTextDocument.FromScannablePages(pages);
            if (text is null && !containsImages && !containsPaths)
            {
                throw new InvalidDataException("This PDF has no text or page graphics to read.");
            }

            return !containsImages && text is { HasEmptyPages: false } ? Attachment.FromPdf(name, text)
                : Attachment.FromScannedPdf(name, OcrSource.FromPdf(source, document.NumberOfPages), text);
        }
        catch (PdfDocumentEncryptedException ex)
        {
            throw new InvalidDataException("Choose an unencrypted PDF.", ex);
        }
        catch (Exception ex) when (ex is PdfDocumentFormatException or FormatException or ArgumentException
            or InvalidOperationException or NotSupportedException)
        {
            throw new InvalidDataException("Unable to extract text from the PDF.", ex);
        }
    }

    internal const int MAX_BYTES = 2 * 1024 * 1024;
}
