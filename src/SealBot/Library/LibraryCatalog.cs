using System.Collections.Immutable;
using System.IO;
using System.Text.Json;

namespace SealBot;

/// <summary>Maintains a small local list of named libraries without reopening their sources at startup.</summary>
internal sealed class LibraryCatalog : ILibraryCatalog
{
    internal LibraryCatalog(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
    }

    internal static ILibraryCatalog Local() => new LibraryCatalog(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SimpleAgent", "libraries-v1.json"));

    /// <inheritdoc/>
    public ImmutableArray<LibraryEntry> Read()
    {
        if (!File.Exists(_path))
        {
            return [];
        }
        if (new FileInfo(_path).Length > MAX_BYTES)
        {
            throw new InvalidDataException("The library catalog is too large.");
        }
        var entries = JsonSerializer.Deserialize<ImmutableArray<LibraryEntry>>(File.ReadAllBytes(_path));
        if (entries.IsDefault || entries.Any(entry => entry is null))
        {
            throw new InvalidDataException("Invalid library catalog.");
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            entry.Validate();
            if (!names.Add(entry.Name))
            {
                throw new InvalidDataException("Duplicate library name. Repair the catalog before making changes.");
            }
        }
        return entries;
    }

    /// <inheritdoc/>
    public async Task<ImmutableArray<LibraryEntry>> SaveAsync(LibraryEntry entry, LibraryEntry? previous,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(entry);
        entry.Validate();
        token.ThrowIfCancellationRequested();
        using var lease = await AcquireAsync(token).ConfigureAwait(false);
        var existing = Read();
        if (previous is not null)
        {
            RequireCurrent(existing, previous);
            if (Same(previous, entry))
            {
                return existing;
            }
        }
        var remaining = existing.Where(item => item.Name != previous?.Name).ToList();
        if (remaining.Any(item => string.Equals(item.Name, entry.Name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("This library name is already in use.");
        }
        remaining.Add(entry);
        var ordered = remaining.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase);
        return await WriteAsync([.. ordered], token).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<ImmutableArray<LibraryEntry>> DeleteAsync(LibraryEntry entry, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(entry);
        using var lease = await AcquireAsync(token).ConfigureAwait(false);
        var existing = Read();
        RequireCurrent(existing, entry);
        return await WriteAsync([.. existing.Where(item => item.Name != entry.Name)], token).ConfigureAwait(false);
    }

    private static bool Same(LibraryEntry left, LibraryEntry right) =>
        left.Name == right.Name && left.Skill == right.Skill && left.Indexed == right.Indexed
        && left.Folder == right.Folder && left.Documents.SequenceEqual(right.Documents);

    private static void RequireCurrent(ImmutableArray<LibraryEntry> entries, LibraryEntry expected)
    {
        if (!entries.Any(entry => Same(entry, expected)))
        {
            throw new InvalidOperationException("This library changed or was removed. Reopen the library editor.");
        }
    }

    private async Task<FileStream> AcquireAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        // Keep the sidecar stable across atomic replacements. Closing the handle releases the lock on crash.
        for (int attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                return File.Open(_path + LOCK_SUFFIX, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException error) when (error.HResult == SHARING_VIOLATION && attempt < LOCK_RETRIES)
            {
                await Task.Delay(_retryDelay, token).ConfigureAwait(false);
            }
        }
    }

    private async Task<ImmutableArray<LibraryEntry>> WriteAsync(ImmutableArray<LibraryEntry> entries,
        CancellationToken token)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(entries);
        if (data.Length > MAX_BYTES)
        {
            throw new InvalidOperationException("The library catalog is full.");
        }
        string temporary = _path + Guid.NewGuid().ToString("N");
        try
        {
            await File.WriteAllBytesAsync(temporary, data, token).ConfigureAwait(false);
            // Windows can briefly deny rename access while another process has the catalog open.
            for (int attempt = 0; ; attempt++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    File.Move(temporary, _path, true);
                    break;
                }
                catch (Exception ex) when (attempt < RENAME_RETRIES && ex is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(_retryDelay, token).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            File.Delete(temporary);
        }
        return entries;
    }

    private const string LOCK_SUFFIX = ".lock";
    private const int SHARING_VIOLATION = unchecked((int)0x80070020);
    private const int LOCK_RETRIES = 100;
    private const int RENAME_RETRIES = 3;
    private static readonly TimeSpan _retryDelay = TimeSpan.FromMilliseconds(50);
    private const int MAX_BYTES = 512 * 1024;
    private readonly string _path;
}
