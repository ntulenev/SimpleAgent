using SimpleAgent.Models.Documents;

namespace SimpleAgent.Abstractions;

/// <summary>Reads selected files and bounded adapter streams using the configured format order.</summary>
public interface IAttachmentLoader
{
    /// <summary>Reads a user-selected file.</summary>
    /// <param name="path">Path selected by the user.</param>
    /// <param name="token">Cancels reading.</param>
    Task<Attachment> LoadAsync(string path, CancellationToken token);

    /// <summary>Dispatches a stream to its first matching handler.</summary>
    /// <param name="stream">Input owned by the caller.</param>
    /// <param name="name">Filename used for format selection.</param>
    /// <param name="local">Whether the input was selected directly from disk.</param>
    /// <param name="token">Cancels decoding.</param>
    Task<Attachment> ReadAsync(Stream stream, string name, bool local, CancellationToken token);
}
