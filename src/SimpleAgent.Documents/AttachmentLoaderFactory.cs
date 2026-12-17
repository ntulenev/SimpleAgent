using SimpleAgent.Abstractions;

namespace SimpleAgent.Tools;

/// <summary>Provides built-in decoders after any handlers explicitly registered by the host.</summary>
public static class AttachmentLoaderFactory
{
    /// <summary>Builds a dispatcher with host overrides before built-in formats.</summary>
    /// <param name="formats">Ordered handlers supplied by the host.</param>
    public static IAttachmentLoader Create(IEnumerable<IAttachmentFormat> formats)
    {
        ArgumentNullException.ThrowIfNull(formats);
        return new AttachmentLoader([.. formats, new ArchiveFormat(), new ImageReader(), new DocxReader(),
            new PdfReader(), new AudioReader(), new SpreadsheetReader(), new TextFormat()]);
    }

    /// <summary>Gets the standalone dispatcher for callers outside a configured host.</summary>
    public static IAttachmentLoader Default { get; } = Create([]);
}
