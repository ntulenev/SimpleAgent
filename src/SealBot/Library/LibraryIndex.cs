using System.IO;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using SimpleAgent.Abstractions;

namespace SealBot;

/// <summary>Coordinates refresh and retrieval for an explicitly indexed local library.</summary>
/// <param name="Entry">Approved files and optional folder.</param>
/// <param name="Root">Local cache directory.</param>
internal sealed record LibraryIndex(LibraryEntry Entry, string Root)
{
    internal string Database => Path.Combine(Root, ChatLibrary.Stamp(Entry, null) + ".sqlite");

    internal async Task<LibraryResult> SearchAsync(string question, IAttachmentLoader loader,
        ILibraryEmbeddings? embeddings, int? window, IProgress<string>? progress, CancellationToken token,
        bool expand = false, IndexedPassage? origin = null)
    {
        token.ThrowIfCancellationRequested();
        Entry.Validate();
        if (!Entry.Indexed)
        {
            throw new InvalidOperationException("Enable local indexing before searching.");
        }
        var paths = LibraryFiles.Discover(Entry.Documents, Entry.Folder, token);
        try
        {
            using var db = LibraryDatabase.Open(Database);
            var summary = await LibraryScan.RunAsync(db, paths, loader, progress, token);
            if (summary.Chunks == 0 || string.IsNullOrWhiteSpace(question))
            {
                return new LibraryResult(summary, []);
            }
            var lexical = origin is null
                ? LibraryDatabase.Search(db, question, token)
                : LibraryDatabase.Follow(db, question, origin.Path, token);
            if (expand && LibraryQuery.Alternatives(question) is { Length: > 0 } variants)
            {
                var extra = LibraryDatabase.Search(db, variants, token);
                lexical = [.. lexical.Concat(extra).DistinctBy(hit => hit.Id)];
            }
            var semantic = embeddings is null || origin is not null
                ? [] : await LibraryVectors.SearchAsync(db, question, embeddings, token);
            token.ThrowIfCancellationRequested();
            var hits = LibraryRanking.Select(question, lexical, semantic, window, token);
            if (hits.Any(item => !paths.Contains(item.Path)))
            {
                throw new InvalidDataException("The selected sources changed. Rebuild the library index.");
            }
            return new LibraryResult(summary, hits);
        }
        catch (SqliteException error)
        {
            throw new IOException("Unable to read the library index. Clear the index and try again.", error);
        }
    }

    internal async Task<IReadOnlyDictionary<string, string>> CompareAsync(IEnumerable<SourceVersion> versions,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(versions);
        token.ThrowIfCancellationRequested();
        var requested = versions.Select(version => version.Key).ToHashSet(StringComparer.Ordinal);
        var current = new Dictionary<string, string>();
        if (requested.Count == 0)
        {
            return current;
        }
        try
        {
            var files = LibraryFiles.Discover(Entry.Documents, Entry.Folder, token);
            foreach (var path in files)
            {
                token.ThrowIfCancellationRequested();
                string key = SourceVersion.Identify(path);
                if (requested.Contains(key))
                {
                    var bytes = await LibraryScan.ReadAsync(path, token);
                    current.Add(key, Convert.ToHexString(SHA256.HashData(bytes)));
                }
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            // Unreadable sources remain unverified. Never substitute a file with the same display name.
            token.ThrowIfCancellationRequested();
        }
        return current;
    }

    internal void Clear()
    {
        if (File.Exists(Database))
        {
            File.Delete(Database);
        }
    }
}
