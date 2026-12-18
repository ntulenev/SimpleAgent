using System.Collections.Immutable;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Skills;

namespace SealBot;

/// <summary>Reads approved desktop inputs and turns retained bytes into local attachments.</summary>
internal interface IDesktopInputLoader
{
    /// <summary>Locates the cache for one approved library.</summary>
    /// <param name="entry">Saved source selection.</param>
    LibraryIndex Index(LibraryEntry entry);

    /// <summary>Captures the selection in order within the retention limit.</summary>
    /// <param name="paths">User-selected paths.</param>
    /// <param name="token">Cancels file reads.</param>
    Task<ImmutableArray<ChatFile>> CaptureAsync(IReadOnlyList<string> paths, CancellationToken token);

    /// <summary>Decodes a retained file without reopening the original path.</summary>
    /// <param name="file">Retained file snapshot.</param>
    /// <param name="loader">Attachment format dispatcher.</param>
    /// <param name="token">Cancels decoding.</param>
    Task<Attachment> DecodeAsync(ChatFile file, IAttachmentLoader loader, CancellationToken token);

    /// <summary>Loads the library after checking the reviewed skill and document selection.</summary>
    /// <param name="entry">Saved document and skill paths.</param>
    /// <param name="preview">Previously reviewed skill text.</param>
    /// <param name="skills">Skill preview service.</param>
    /// <param name="attachments">Attachment format dispatcher.</param>
    /// <param name="token">Cancels loading.</param>
    /// <param name="progress">Optional index progress for the library editor.</param>
    Task<ChatLibrary> OpenAsync(LibraryEntry entry, string? preview, ISkillLoader skills,
        IAttachmentLoader attachments, CancellationToken token, IProgress<string>? progress = null);
}
