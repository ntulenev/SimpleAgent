using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Recognizes ZIP files without depending on the service for opening individual members.</summary>
internal sealed class ArchiveFormat : IAttachmentFormat
{
    /// <inheritdoc/>
    public bool Supports(string extension)
    {
        ArgumentNullException.ThrowIfNull(extension);
        return extension == ZIP;
    }

    /// <inheritdoc/>
    public Task<Attachment> ReadAsync(Stream stream, string name, bool local, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(name);
        return ArchiveReader.LoadAsync(stream, name, token);
    }

    private const string ZIP = ".zip";
}
