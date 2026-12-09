using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Reads a bounded snapshot of the single file selected on the command line.</summary>
internal static class AttachmentReader
{
    internal static async Task<Attachment> LoadAsync(string path, CancellationToken token)
    {
        using FileStream stream = File.OpenRead(path);
        byte[] bytes = new byte[Attachment.MAX_BYTES + 1];
        int count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, token);
        return Attachment.FromUtf8(Path.GetFileName(path), bytes.AsSpan(0, count));
    }
}
