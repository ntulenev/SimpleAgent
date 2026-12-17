using System.IO.Compression;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Indexes local ZIP files and decodes selected entries in memory.</summary>
public sealed class ArchiveReader : IArchiveMemberReader
{
    /// <summary>Uses the built-in formats for a standalone reader.</summary>
    public ArchiveReader() : this(AttachmentLoaderFactory.Default) { }

    /// <summary>Uses the host's ordered attachment handlers.</summary>
    /// <param name="loader">Dispatcher shared with local files.</param>
    public ArchiveReader(IAttachmentLoader loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        _loader = loader;
    }

    internal static async Task<Attachment> LoadAsync(Stream stream, string name, CancellationToken token)
    {
        if (stream.Length is 0 or > ArchiveBundle.MAX_BYTES)
        {
            throw new InvalidDataException("Choose a nonempty ZIP of at most 4 MiB.");
        }

        var bytes = new byte[checked((int)stream.Length)];
        await stream.ReadExactlyAsync(bytes, token);
        using var buffer = new MemoryStream(bytes, writable: false);
        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read);
        if (zip.Entries.Count > ArchiveBundle.MAX_ENTRIES)
        {
            throw new InvalidDataException("ZIP archives can contain at most 32 entries.");
        }

        var members = new List<ArchiveMember>();
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (entry.IsEncrypted)
            {
                throw new InvalidDataException("Choose an unencrypted ZIP.");
            }

            if (entry.FullName.EndsWith(ArchiveMember.SEPARATOR))
            {
                if (entry.Length != 0)
                {
                    throw new InvalidDataException("ZIP directories must be empty.");
                }

                continue;
            }

            members.Add(new ArchiveMember(entry.FullName, entry.Length));
        }

        return Attachment.FromArchive(name, new ArchiveBundle(bytes, members));
    }

    /// <inheritdoc/>
    public async Task<Attachment> OpenAsync(ArchiveBundle archive, ArchiveMember member, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(member);
        member = archive.Find(member.Path);
        int limit = member.Extension switch
        {
            ".txt" or ".md" or ".json" => Attachment.MAX_BYTES,
            ".csv" or ".xlsx" => SpreadsheetReader.MAX_BYTES,
            ".pdf" => PdfReader.MAX_BYTES,
            _ => throw new InvalidDataException("Choose a TXT, Markdown, JSON, PDF, CSV or XLSX member.")
        };
        if (member.Length > limit)
        {
            throw new InvalidDataException($"The selected ZIP member exceeds its {limit}-byte reader limit.");
        }

        using var compressed = archive.OpenRead();
        using var zip = new ZipArchive(compressed, ZipArchiveMode.Read);
        var entry = zip.GetEntry(member.Path) ?? throw new InvalidDataException("Missing ZIP member.");
        using var input = entry.Open();
        var bytes = new byte[checked((int)member.Length)];
        await input.ReadExactlyAsync(bytes, token);
        if (input.ReadByte() != -1)
        {
            throw new InvalidDataException("ZIP member exceeds its declared length.");
        }

        using var data = new MemoryStream(bytes, writable: false);
        return await _loader.ReadAsync(data, member.Path, false, token);
    }

    private readonly IAttachmentLoader _loader;
}
