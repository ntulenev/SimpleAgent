using System.Collections.Immutable;
using System.IO;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Skills;

namespace SealBot;

/// <summary>Reads local desktop files and applies the shared checks for opening a library.</summary>
internal sealed class DesktopInputLoader : IDesktopInputLoader
{
    internal DesktopInputLoader() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SimpleAgent", "libraries-v1"))
    {
    }

    internal DesktopInputLoader(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = root;
    }

    /// <inheritdoc/>
    public LibraryIndex Index(LibraryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return new LibraryIndex(entry, _root);
    }

    /// <inheritdoc/>
    public async Task<ImmutableArray<ChatFile>> CaptureAsync(IReadOnlyList<string> paths,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var result = ImmutableArray.CreateBuilder<ChatFile>();
        int available = ChatFile.MAX_BYTES;
        foreach (string path in paths)
        {
            token.ThrowIfCancellationRequested();
            using var input = File.OpenRead(path);
            if (input.Length > available)
            {
                return [];
            }
            byte[] data = new byte[input.Length];
            await input.ReadExactlyAsync(data, token);
            available -= data.Length;
            result.Add(new ChatFile(Path.GetFileName(path), data));
        }
        return result.ToImmutable();
    }

    /// <inheritdoc/>
    public async Task<Attachment> DecodeAsync(ChatFile file, IAttachmentLoader loader, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(loader);
        using var stream = new MemoryStream(file.CopyBytes(), writable: false);
        return await loader.ReadAsync(stream, file.Name, true, token);
    }

    /// <inheritdoc/>
    public async Task<ChatLibrary> OpenAsync(LibraryEntry entry, string? preview, ISkillLoader skills,
        IAttachmentLoader attachments, CancellationToken token, IProgress<string>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(skills);
        ArgumentNullException.ThrowIfNull(attachments);
        token.ThrowIfCancellationRequested();
        entry.Validate();
        if (entry.Skill is not null && skills.Preview(Path.GetDirectoryName(entry.Skill)!) != preview)
        {
            throw new InvalidOperationException("The skill changed. Select it again to review the new text.");
        }
        if (entry.Indexed)
        {
            var index = Index(entry);
            var scan = await index.SearchAsync(string.Empty, attachments, null, null, progress, token);
            return new ChatLibrary(entry, new KnowledgeBase([]), preview) { Index = index, Summary = scan.Summary };
        }
        List<Attachment> files = [];
        foreach (var path in entry.Documents)
        {
            token.ThrowIfCancellationRequested();
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            {
                throw new ArgumentException("Choose regular documents instead of links.");
            }
            files.Add(await attachments.LoadAsync(path, token));
        }
        return new(entry, new KnowledgeBase(files), preview);
    }

    private readonly string _root;
}
