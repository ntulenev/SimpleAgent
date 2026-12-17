using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Allows tables and text PDFs without enabling local OCR for external content.</summary>
public sealed class DownloadDecoder : IDownloadDecoder
{
    /// <summary>Uses the built-in formats for a standalone reader.</summary>
    public DownloadDecoder() : this(AttachmentLoaderFactory.Default) { }

    /// <summary>Uses the host's ordered attachment handlers.</summary>
    /// <param name="loader">Dispatcher shared with local files.</param>
    public DownloadDecoder(IAttachmentLoader loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        _loader = loader;
    }

    /// <inheritdoc/>
    public int Limit(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Path.GetExtension(name).ToLowerInvariant() switch
        {
            ".pdf" => PdfReader.MAX_BYTES,
            ".csv" or ".xlsx" => SpreadsheetReader.MAX_BYTES,
            _ => throw new InvalidDataException("Expected a PDF, CSV or XLSX document.")
        };
    }

    /// <inheritdoc/>
    public Task<Attachment> DecodeAsync(Stream content, string name, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(content);
        _ = Limit(name);
        return _loader.ReadAsync(content, name, false, token);
    }

    private readonly IAttachmentLoader _loader;
}
