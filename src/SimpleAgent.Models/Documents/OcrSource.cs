using System.Collections.Immutable;

namespace SimpleAgent.Models.Documents;

/// <summary>The original validated attachment bytes available for local optical recognition.</summary>
public sealed class OcrSource
{
    private OcrSource(ReadOnlySpan<byte> bytes, int pages, bool pdf)
    {
        if (bytes.IsEmpty || bytes.Length > MAX_BYTES || pages is < 1 or > PdfTextDocument.MAX_PAGES)
        {
            throw new InvalidDataException("OCR requires a nonempty attachment up to 2 MiB and 1 to 32 pages.");
        }

        Bytes = ImmutableArray.Create(bytes);
        PageCount = pages;
        IsPdf = pdf;
    }

    /// <summary>Retains the encoded source image at its original resolution.</summary>
    /// <param name="bytes">The validated PNG or JPEG bytes.</param>
    public static OcrSource FromImage(ReadOnlySpan<byte> bytes) => new(bytes, 1, false);

    /// <summary>Retains the original PDF so one physical page can be rendered on demand.</summary>
    /// <param name="bytes">The validated, unencrypted PDF.</param>
    /// <param name="pages">The number of physical pages.</param>
    public static OcrSource FromPdf(ReadOnlySpan<byte> bytes, int pages) => new(bytes, pages, true);

    /// <summary>Gets the snapshot of the original encoded file.</summary>
    public ImmutableArray<byte> Bytes { get; }

    /// <summary>Gets the number of selectable physical pages, or one for a picture.</summary>
    public int PageCount { get; }

    /// <summary>Gets whether the original file requires PDF rasterization.</summary>
    public bool IsPdf { get; }

    private const int MAX_BYTES = 2 * 1024 * 1024;
}
