using System.IO;
using System.Text.Json;

namespace SealBot;

/// <summary>Loads a matching local library only after verifying the saved manifest fingerprint.</summary>
internal sealed class ChatLibraryRestorer : IChatLibraryRestorer
{
    internal ChatLibraryRestorer(ILibraryCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
    }

    /// <inheritdoc/>
    public async Task<ChatLibrary?> RestoreAsync(ChatSettings settings, IChatSession session,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(session);
        try
        {
            token.ThrowIfCancellationRequested();
            var entries = _catalog.Read();
            token.ThrowIfCancellationRequested();
            var entry = entries.FirstOrDefault(candidate => candidate.Name == settings.Library);
            if (entry is null)
            {
                return null;
            }
            entry.Validate();
            string? preview = entry.Skill is null ? null : session.Skills.Preview(Path.GetDirectoryName(entry.Skill)!);
            if (ChatLibrary.Stamp(entry, preview) != settings.Fingerprint)
            {
                return null;
            }
            return await ChatLibrary.OpenAsync(entry, preview, session.Skills, session.Attachments,
                token);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or InvalidDataException or JsonException or FormatException or NotSupportedException)
        {
            return null;
        }
    }

    private readonly ILibraryCatalog _catalog;
}
