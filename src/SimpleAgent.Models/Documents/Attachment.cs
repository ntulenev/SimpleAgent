using System.Text;

namespace SimpleAgent.Models.Documents;

/// <summary>An immutable, size-limited UTF-8 document explicitly supplied for a run.</summary>
public sealed class Attachment
{
    private Attachment(string name, string content)
    {
        Name = name;
        Content = content;
    }

    /// <summary>Decodes the selected bytes and rejects oversized or binary content.</summary>
    /// <param name="name">The display name shared with the provider.</param>
    /// <param name="bytes">The original document bytes.</param>
    public static Attachment FromUtf8(string name, ReadOnlySpan<byte> bytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (bytes.Length > MAX_BYTES)
        {
            throw new InvalidDataException("The attachment exceeds 32 KiB.");
        }

        string content = Utf8.GetString(bytes).TrimStart(BYTE_ORDER_MARK);
        if (content.Contains(NULL_CHARACTER))
        {
            throw new InvalidDataException("The attachment must contain UTF-8 text.");
        }

        return new Attachment(name, content);
    }

    /// <summary>Gets the document's display name.</summary>
    public string Name { get; }
    /// <summary>Gets the validated text.</summary>
    public string Content { get; }

    /// <summary>The maximum original size, including a UTF-8 byte order mark.</summary>
    public const int MAX_BYTES = 32 * 1024;
    private const char NULL_CHARACTER = '\0';
    private const char BYTE_ORDER_MARK = '\uFEFF';
    private static readonly UTF8Encoding Utf8 = new(false, true);
}
