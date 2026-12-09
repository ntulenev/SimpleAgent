using System.Text;

namespace SimpleAgent.Tools;

/// <summary>Snapshots one explicitly selected UTF-8 document for the file tool.</summary>
/// <param name="Name">The display name shared with the model.</param>
/// <param name="Content">The validated text supplied when the tool runs.</param>
internal sealed record Attachment(string Name, string Content)
{
    internal static async Task<Attachment> LoadAsync(string path, CancellationToken token)
    {
        using FileStream stream = File.OpenRead(path);
        if (stream.Length > MAX_BYTES)
        {
            throw new InvalidDataException("The attachment exceeds 32 KiB.");
        }

        byte[] bytes = new byte[MAX_BYTES + 1];
        int count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, token);
        if (count > MAX_BYTES)
        {
            throw new InvalidDataException("The attachment exceeds 32 KiB.");
        }

        string text = Utf8.GetString(bytes, 0, count).TrimStart(BYTE_ORDER_MARK);
        if (text.Contains(NULL_CHARACTER))
        {
            throw new InvalidDataException("The attachment must contain UTF-8 text.");
        }

        return new(Path.GetFileName(path), text);
    }

    private const int MAX_BYTES = 32 * 1024;
    private const char NULL_CHARACTER = '\0';
    private const char BYTE_ORDER_MARK = '\uFEFF';
    private static readonly UTF8Encoding Utf8 = new(false, true);
}
