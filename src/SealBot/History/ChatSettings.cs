using System.Collections.Immutable;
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
        new(mode, library?.Entry.Name, library?.Fingerprint,
            [.. files.Select(file => file.Name)]);
}
