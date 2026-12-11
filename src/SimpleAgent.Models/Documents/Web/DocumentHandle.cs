using System.Globalization;

namespace SimpleAgent.Models.Documents;

/// <summary>Identifies a local attachment, ZIP member or web document within a task.</summary>
public sealed record DocumentHandle
{
    private DocumentHandle(string value) => Value = value;

    /// <summary>Creates the handle for the next one-based catalog entry.</summary>
    /// <param name="number">The positive catalog entry number.</param>
    public static DocumentHandle ForWebDocument(int number)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(number);
        return new DocumentHandle(WEB_PREFIX + number.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Creates a handle for an opened archive member.</summary>
    /// <param name="number">The positive entry number in the run's opened-member catalog.</param>
    public static DocumentHandle ForArchiveMember(int number)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(number);
        return new DocumentHandle(ZIP_PREFIX + number.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Gets whether this handle identifies a member of the local ZIP.</summary>
    public bool IsArchiveMember => Value.StartsWith(ZIP_PREFIX, StringComparison.Ordinal);

    /// <summary>Creates a stable handle for a file attached to a chat message.</summary>
    /// <param name="number">The one-based position in the attachment list.</param>
    public static DocumentHandle ForAttachment(int number)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(number);
        return new DocumentHandle(ATTACHMENT_PREFIX + number.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Gets whether this handle identifies a numbered chat attachment.</summary>
    public bool IsAttachment => Value.StartsWith(ATTACHMENT_PREFIX, StringComparison.Ordinal);

    /// <summary>Reads a canonical document handle supplied by the caller.</summary>
    /// <param name="value">The local handle or a numbered handle such as web1 or zip1.</param>
    public static DocumentHandle Parse(string value)
    {
        if (value == LOCAL_NAME)
        {
            return Local;
        }

        string prefix = value?.StartsWith(ZIP_PREFIX, StringComparison.Ordinal) == true ? ZIP_PREFIX :
            value?.StartsWith(ATTACHMENT_PREFIX, StringComparison.Ordinal) == true ? ATTACHMENT_PREFIX : WEB_PREFIX;
        if (value is null || !value.StartsWith(prefix, StringComparison.Ordinal) ||
            !int.TryParse(value.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture,
                out int number) || number < 1)
        {
            throw new FormatException("Unknown web document handle.");
        }

        var handle = new DocumentHandle(prefix + number.ToString(CultureInfo.InvariantCulture));
        return handle.Value == value ? handle : throw new FormatException("Unknown web document handle.");
    }

    /// <summary>Gets the wire value used by the document tools.</summary>
    public string Value { get; }

    /// <summary>Gets the handle reserved for the command-line attachment.</summary>
    public static DocumentHandle Local { get; } = new(LOCAL_NAME);

    /// <summary>The protocol name for the command-line attachment.</summary>
    public const string LOCAL_NAME = "local";
    private const string WEB_PREFIX = "web";
    private const string ZIP_PREFIX = "zip";
    private const string ATTACHMENT_PREFIX = "file";
}
