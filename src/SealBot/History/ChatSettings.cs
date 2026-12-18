using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using SimpleAgent.Models.Runs;

namespace SealBot;

/// <summary>Per-answer research settings and references to explicitly retained inputs.</summary>
/// <param name="Mode">Research mode in use when the request started.</param>
/// <param name="Library">Catalog name, if any.</param>
/// <param name="Fingerprint">Digest of the selected library paths and reviewed skill.</param>
/// <param name="Names">Display names of the retained attachments in tool order.</param>
internal sealed record ChatSettings(ResearchMode Mode, string? Library, string? Fingerprint,
    ImmutableArray<string> Names)
{
    internal static ChatSettings Capture(ResearchMode mode, ChatLibrary? library, ImmutableArray<ChatFile> files) =>
        new(mode, library?.Entry.Name, library is null ? null : Stamp(library.Entry, library.Preview),
            [.. files.Select(file => file.Name)]);

    internal async Task<ChatLibrary?> RestoreAsync(ILibraryCatalog catalog, IChatSession session,
        CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var entries = catalog.Read();
            token.ThrowIfCancellationRequested();
            var entry = entries.FirstOrDefault(candidate => candidate.Name == Library);
            if (entry is null)
            {
                return null;
            }
            entry.Validate();
            string? preview = entry.Skill is null ? null : session.Skills.Preview(Path.GetDirectoryName(entry.Skill)!);
            if (Stamp(entry, preview) != Fingerprint)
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

    private static string Stamp(LibraryEntry entry, string? preview) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { entry, preview })));
}
