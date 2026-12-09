using System.Globalization;

namespace SimpleAgent.Models.Documents;

/// <summary>Identifies the local attachment or a numbered web document within one task.</summary>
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

    /// <summary>Reads a canonical document handle supplied by the caller.</summary>
    /// <param name="value">The local handle or a web handle such as web1.</param>
    public static DocumentHandle Parse(string value)
    {
        if (value == LOCAL_NAME)
        {
            return Local;
        }

        if (value is null || !value.StartsWith(WEB_PREFIX, StringComparison.Ordinal) ||
            !int.TryParse(value.AsSpan(WEB_PREFIX.Length), NumberStyles.None, CultureInfo.InvariantCulture,
                out int number) || number < 1)
        {
            throw new FormatException("Unknown web document handle.");
        }

        var handle = ForWebDocument(number);
        return handle.Value == value ? handle : throw new FormatException("Unknown web document handle.");
    }

    /// <summary>Gets the wire value used by the document tools.</summary>
    public string Value { get; }

    /// <summary>Gets the handle reserved for the command-line attachment.</summary>
    public static DocumentHandle Local { get; } = new(LOCAL_NAME);

    /// <summary>The protocol name for the command-line attachment.</summary>
    public const string LOCAL_NAME = "local";
    private const string WEB_PREFIX = "web";
}
