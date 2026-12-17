using System.Collections.Immutable;

namespace SimpleAgent.Models.Documents;

/// <summary>Retains the compressed local input and its bounded directory for one task.</summary>
public sealed class ArchiveBundle
{
    /// <summary>Creates a snapshot of the ZIP bytes and the indexed file entries.</summary>
    /// <param name="bytes">The original compressed input.</param>
    /// <param name="members">File entries in directory order.</param>
    public ArchiveBundle(ReadOnlySpan<byte> bytes, IEnumerable<ArchiveMember> members)
    {
        ArgumentNullException.ThrowIfNull(members);
        if (bytes.IsEmpty || bytes.Length > MAX_BYTES)
        {
            throw new InvalidDataException("Choose a nonempty ZIP of at most 4 MiB.");
        }

        Members = [.. members.Take(MAX_ENTRIES + 1)];
        if (Members.IsEmpty || Members.Length > MAX_ENTRIES || Members.Contains(null!) ||
            Members.DistinctBy(member => member.Path, StringComparer.Ordinal).Count() != Members.Length ||
            Members.Sum(member => member.Length) > MAX_EXPANDED_BYTES)
        {
            throw new InvalidDataException("Choose a ZIP with unique file paths, up to 32 entries and 8 MiB expanded.");
        }

        _bytes = bytes.ToArray();
    }

    /// <summary>Looks up an exact file path from the archive listing.</summary>
    /// <param name="path">The case-sensitive path chosen by the model.</param>
    public ArchiveMember Find(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Members.FirstOrDefault(member => member.Path == path)
            ?? throw new FormatException("Unknown ZIP member. Use archive_list for exact paths.");
    }

    /// <summary>Opens a read-only view of the originally supplied ZIP.</summary>
    public Stream OpenRead() => new MemoryStream(_bytes, writable: false);

    /// <summary>Gets the indexed files.</summary>
    public ImmutableArray<ArchiveMember> Members { get; }
    /// <summary>Maximum compressed ZIP size.</summary>
    public const int MAX_BYTES = 4 * 1024 * 1024;
    /// <summary>Maximum combined uncompressed size of the outer archive entries.</summary>
    public const int MAX_EXPANDED_BYTES = 8 * 1024 * 1024;
    /// <summary>Maximum directory entries including folders.</summary>
    public const int MAX_ENTRIES = 32;
    private readonly byte[] _bytes;
}
