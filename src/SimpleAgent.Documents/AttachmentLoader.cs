using System.Collections.Immutable;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Dispatches local and streamed documents through an immutable list of handlers.</summary>
internal sealed class AttachmentLoader : IAttachmentLoader
{
    internal AttachmentLoader(IEnumerable<IAttachmentFormat> formats)
    {
        ArgumentNullException.ThrowIfNull(formats);
        _formats = [.. formats];
    }

    /// <inheritdoc/>
    public async Task<Attachment> LoadAsync(string path, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        token.ThrowIfCancellationRequested();
        using var stream = File.OpenRead(path);
        return await ReadAsync(stream, Path.GetFileName(path), true, token);
    }

    /// <inheritdoc/>
    public Task<Attachment> ReadAsync(Stream stream, string name, bool local, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(name);
        token.ThrowIfCancellationRequested();
        var format = AttachmentReader.Select(_formats, Path.GetExtension(name).ToLowerInvariant());
        return format.ReadAsync(stream, name, local, token);
    }

    private readonly ImmutableArray<IAttachmentFormat> _formats;
}
