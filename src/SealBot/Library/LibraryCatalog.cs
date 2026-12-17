using System.Collections.Immutable;
using System.IO;
using System.Text.Json;

namespace SealBot;

/// <summary>Maintains a small local list of named libraries without reopening their sources at startup.</summary>
internal sealed class LibraryCatalog : ILibraryCatalog
{
    internal LibraryCatalog(string path) => _path = path;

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
        foreach (var entry in entries)
        {
            entry.Validate();
        }
        return entries;
    }

    /// <inheritdoc/>
    public Task<ImmutableArray<LibraryEntry>> SaveAsync(LibraryEntry entry, string? previous, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(entry);
        entry.Validate();
        token.ThrowIfCancellationRequested();
        var existing = Read();
        if (previous == entry.Name && existing.Any(item => item.Name == previous
            && item.Skill == entry.Skill && item.Documents.SequenceEqual(entry.Documents)))
        {
            return Task.FromResult(existing);
        }
        var remaining = existing.Where(item => item.Name != previous).ToList();
        if (remaining.Any(item => string.Equals(item.Name, entry.Name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("This library name is already in use.");
        }
        remaining.Add(entry);
        return WriteAsync([.. remaining.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)], token);
    }

    /// <inheritdoc/>
    public Task<ImmutableArray<LibraryEntry>> DeleteAsync(string name, CancellationToken token) =>
        WriteAsync([.. Read().Where(item => item.Name != name)], token);

    private async Task<ImmutableArray<LibraryEntry>> WriteAsync(ImmutableArray<LibraryEntry> entries,
        CancellationToken token)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(entries);
        if (data.Length > MAX_BYTES)
        {
            throw new InvalidOperationException("The library catalog is full.");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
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

    private const int RENAME_RETRIES = 3;
    private static readonly TimeSpan _retryDelay = TimeSpan.FromMilliseconds(50);
    private const int MAX_BYTES = 512 * 1024;
    private readonly string _path;
}
