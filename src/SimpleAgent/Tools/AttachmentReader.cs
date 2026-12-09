using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Reads a bounded snapshot of the single file selected on the command line.</summary>
internal static class AttachmentReader
{
    internal static async Task<Attachment> LoadAsync(string path, CancellationToken token)
    {
        using FileStream stream = File.OpenRead(path);
        string extension = Path.GetExtension(path);
        if (extension.ToLowerInvariant() is ".png" or ".jpg" or ".jpeg")
        {
            return await ImageReader.LoadAsync(stream, Path.GetFileName(path), token);
        }

        if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return await PdfReader.LoadAsync(stream, Path.GetFileName(path), token);
        }

        bool csv = extension.Equals(".csv", StringComparison.OrdinalIgnoreCase);
        if (csv || extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return await SpreadsheetReader.LoadAsync(stream, Path.GetFileName(path), csv, token);
        }

        byte[] bytes = new byte[Attachment.MAX_BYTES + 1];
        int count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, token);
        return Attachment.FromUtf8(Path.GetFileName(path), bytes.AsSpan(0, count));
    }
}
