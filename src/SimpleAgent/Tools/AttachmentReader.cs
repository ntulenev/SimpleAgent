using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Reads a bounded snapshot of the single file selected on the command line.</summary>
internal static class AttachmentReader
{
    internal static async Task<Attachment> LoadAsync(string path, CancellationToken token)
    {
        using FileStream stream = File.OpenRead(path);
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".zip")
        {
            return await ArchiveReader.LoadAsync(stream, Path.GetFileName(path), token);
        }

        if (extension is ".png" or ".jpg" or ".jpeg")
        {
            return await ImageReader.LoadAsync(stream, Path.GetFileName(path), token);
        }

        if (extension == ".docx")
        {
            return DocxReader.Load(stream, Path.GetFileName(path), token);
        }

        if (extension == ".pdf")
        {
            return await PdfReader.LoadAsync(stream, Path.GetFileName(path), token, allowLocalOcr: true);
        }

        if (extension is ".wav" or ".mp3")
        {
            return AudioReader.Load(stream, Path.GetFileName(path), extension == ".mp3", token);
        }

        bool csv = extension == ".csv";
        if (csv || extension == ".xlsx")
        {
            return await SpreadsheetReader.LoadAsync(stream, Path.GetFileName(path), csv, token);
        }

        byte[] bytes = new byte[Attachment.MAX_BYTES + 1];
        int count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, token);
        var text = Attachment.FromUtf8(Path.GetFileName(path), bytes.AsSpan(0, count));
        return extension == ".json" ? JsonRecordReader.Decode(text, token) : text;
    }
}
