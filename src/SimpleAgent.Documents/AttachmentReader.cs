using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Chooses one decoder in priority order, retaining the text fallback for unknown local extensions.</summary>
public static class AttachmentReader
{
    /// <summary>Reads a bounded local file selected by the user.</summary>
    /// <param name="path">The local path.</param>
    /// <param name="token">Cancels reading.</param>
    public static Task<Attachment> LoadAsync(string path, CancellationToken token) =>
        AttachmentLoaderFactory.Default.LoadAsync(path, token);

    internal static Task<Attachment> ReadAsync(Stream stream, string name, bool local, CancellationToken token) =>
        AttachmentLoaderFactory.Default.ReadAsync(stream, name, local, token);

    internal static IAttachmentFormat Select(IEnumerable<IAttachmentFormat> formats, string extension) =>
        formats.First(format => format.Supports(extension));
}
