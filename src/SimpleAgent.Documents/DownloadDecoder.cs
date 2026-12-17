using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Allows tables and text PDFs without enabling local OCR for external content.</summary>
public sealed class DownloadDecoder : IDownloadDecoder
{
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
        return AttachmentReader.ReadAsync(content, name, false, token);
    }
}
