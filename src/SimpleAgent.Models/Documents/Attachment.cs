using System.Collections.Immutable;
using System.Text;
using SimpleAgent.Models.Tables;

namespace SimpleAgent.Models.Documents;

/// <summary>An immutable snapshot of the one file selected for a task.</summary>
public sealed class Attachment
{
    private Attachment(string name, string? content, ImmutableArray<TableSheet> sheets)
    {
        Name = name;
        _content = content;
        Sheets = sheets;
    }

    /// <summary>Decodes the selected bytes and rejects oversized or binary content.</summary>
    /// <param name="name">The display name shared with the provider.</param>
    /// <param name="bytes">The original document bytes.</param>
    public static Attachment FromUtf8(string name, ReadOnlySpan<byte> bytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (bytes.Length > MAX_BYTES)
        {
            throw new InvalidDataException("The attachment exceeds 32 KiB.");
        }

        string content = _utf8.GetString(bytes).TrimStart(BYTE_ORDER_MARK);
        if (content.Contains(NULL_CHARACTER))
        {
            throw new InvalidDataException("The attachment must contain UTF-8 text.");
        }

        return new Attachment(name, content, []);
    }

    /// <summary>Pairs the raw JSON text with its locally indexed record arrays.</summary>
    /// <param name="text">The validated UTF-8 snapshot.</param>
    /// <param name="index">The arrays available to the query tools or the parsing diagnostic.</param>
    public static Attachment FromJson(Attachment text, JsonRecordIndex index)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(index);
        return new Attachment(text.Name, text.Content, index.Arrays) { Json = index };
    }

    /// <summary>Gets the structured index of a JSON attachment.</summary>
    public JsonRecordIndex? Json { get; private init; }

    /// <summary>Attaches parsed sheets to a binary workbook or to the original text snapshot.</summary>
    /// <param name="name">The workbook display name.</param>
    /// <param name="sheets">The parsed sheets in file order.</param>
    /// <param name="text">The optional matching UTF-8 snapshot for the text reader.</param>
    public static Attachment FromSheets(string name, IEnumerable<TableSheet> sheets, Attachment? text = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(sheets);
        var snapshot = sheets.ToImmutableArray();
        if (snapshot.IsEmpty || snapshot.Contains(null!) ||
            snapshot.DistinctBy(sheet => sheet.Name, StringComparer.OrdinalIgnoreCase).Count() != snapshot.Length ||
            (text is not null && (!text.HasText || text.Name != name)))
        {
            throw new ArgumentException("Expected uniquely named sheets belonging to one attachment.");
        }

        return new Attachment(name, text?._content, snapshot);
    }

    /// <summary>Attaches the compressed bytes and directory of a selected local ZIP.</summary>
    /// <param name="name">The source basename.</param>
    /// <param name="archive">The validated ZIP snapshot.</param>
    public static Attachment FromArchive(string name, ArchiveBundle archive)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(archive);
        return new Attachment(name, null, []) { Archive = archive };
    }

    /// <summary>Gets the local ZIP available for listing and selective opening.</summary>
    public ArchiveBundle? Archive { get; private init; }

    /// <summary>Attaches decoded audio for a single voice note.</summary>
    /// <param name="name">The source basename.</param>
    /// <param name="audio">The duration-limited recording.</param>
    public static Attachment FromAudio(string name, VoiceNote audio)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(audio);
        return new Attachment(name, null, []) { Audio = audio };
    }

    /// <summary>Gets the decoded voice note for an audio attachment.</summary>
    public VoiceNote? Audio { get; private init; }

    /// <summary>Attaches the locally indexed Word document body.</summary>
    /// <param name="name">The source basename.</param>
    /// <param name="document">The searchable body paragraphs and rows.</param>
    public static Attachment FromWord(string name, WordTextDocument document)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(document);
        return new Attachment(name, null, []) { Word = document };
    }

    /// <summary>Gets the Word passage index for a DOCX attachment.</summary>
    public WordTextDocument? Word { get; private init; }

    /// <summary>Attaches a locally extracted PDF text snapshot.</summary>
    /// <param name="name">The source basename.</param>
    /// <param name="pdf">The physical pages in reading order.</param>
    public static Attachment FromPdf(string name, PdfTextDocument pdf)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(pdf);
        return new Attachment(name, null, []) { Pdf = pdf };
    }

    /// <summary>Attaches a PDF with at least one page that can be read using local OCR.</summary>
    /// <param name="name">The source basename.</param>
    /// <param name="source">The original PDF snapshot.</param>
    /// <param name="text">The optional matching selectable text index.</param>
    public static Attachment FromScannedPdf(string name, OcrSource source, PdfTextDocument? text = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(source);
        if (!source.IsPdf || (text is not null && text.PageCount != source.PageCount))
        {
            throw new ArgumentException("Expected a PDF and matching physical pages.");
        }

        return new Attachment(name, null, []) { Ocr = source, Pdf = text };
    }

    /// <summary>Gets the validated local source available to the OCR reader.</summary>
    public OcrSource? Ocr { get; private init; }

    /// <summary>Gets the searchable page text for a PDF attachment.</summary>
    public PdfTextDocument? Pdf { get; private init; }

    /// <summary>Associates a prepared image with the selected file.</summary>
    /// <param name="name">The source basename.</param>
    /// <param name="image">The bounded preview.</param>
    /// <param name="original">The original encoded image retained for local OCR.</param>
    public static Attachment FromImage(string name, ImagePreview image, OcrSource? original = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(image);
        if (original is { IsPdf: true })
        {
            throw new ArgumentException("Expected a source image.", nameof(original));
        }

        return new Attachment(name, null, []) { Image = image, Ocr = original };
    }

    /// <summary>Gets the image preview, when this attachment is a picture.</summary>
    public ImagePreview? Image { get; private init; }

    /// <summary>Gets the workbook sheets in source order.</summary>
    public ImmutableArray<TableSheet> Sheets { get; }

    /// <summary>Gets whether evidence can be cited by text line or physical PDF page.</summary>
    public bool CanFindEvidence => Pdf is not null ||
        (HasText && Path.GetExtension(Name).ToLowerInvariant() is ".txt" or ".md");

    /// <summary>Gets whether a full text snapshot is available to read_file.</summary>
    public bool HasText => _content is not null;

    /// <summary>Gets the document's display name.</summary>
    public string Name { get; }
    /// <summary>Gets the validated text.</summary>
    public string Content => _content ?? throw new InvalidOperationException("This attachment has no raw text view.");

    /// <summary>The maximum original size, including a UTF-8 byte order mark.</summary>
    public const int MAX_BYTES = 32 * 1024;
    private const char NULL_CHARACTER = '\0';
    private const char BYTE_ORDER_MARK = '\uFEFF';
    private readonly string? _content;
    private static readonly UTF8Encoding _utf8 = new(false, true);
}
