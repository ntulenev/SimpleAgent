using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Recognizes one family of file extensions and owns the corresponding decoder.</summary>
public interface IAttachmentFormat
{
    /// <summary>Reports whether the format owns this normalized extension.</summary>
    /// <param name="extension">The lowercase extension including its leading dot.</param>
    bool Supports(string extension);

    /// <summary>Decodes a recognized input and fails on malformed content.</summary>
    /// <param name="stream">The open input stream.</param>
    /// <param name="name">The selected name or archive path.</param>
    /// <param name="local">Whether the input was selected directly from disk.</param>
    /// <param name="token">Cancels decoding.</param>
    Task<Attachment> ReadAsync(Stream stream, string name, bool local, CancellationToken token);
}
