using System.IO;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;

namespace SealBot;

/// <summary>Atomically replaces changed documents and removes passages for deleted sources.</summary>
internal static class LibraryScan
{
    internal static async Task<IndexSummary> RunAsync(SqliteConnection db, IReadOnlyList<string> paths,
        IAttachmentLoader loader, IProgress<string>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var existing = new Dictionary<string, (string Digest, string Label)>(StringComparer.Ordinal);
        command.CommandText = "SELECT path,digest,label FROM files";
        using (var rows = command.ExecuteReader())
        {
            while (rows.Read())
            {
                existing.Add(rows.GetString(0), (rows.GetString(1), rows.GetString(LABEL_COLUMN)));
            }
        }
        var duplicates = paths.GroupBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int updated = 0;
        long remaining = MAX_BYTES;
        for (int i = 0; i < paths.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            string path = paths[i];
            string name = Path.GetFileName(path);
            string label = duplicates.Contains(name) ? $"{i + 1}-{name}" : name;
            progress?.Report($"Indexing {i + 1} of {paths.Count} · {name}");
            byte[] data = await ReadAsync(path, token);
            remaining -= data.Length;
            if (remaining < 0)
            {
                throw new InvalidDataException("A library can contain up to 256 MiB of source files.");
            }
            string digest = Convert.ToHexString(SHA256.HashData(data));
            if (existing.Remove(path, out var saved) && saved == (digest, label))
            {
                continue;
            }
            using var stream = new MemoryStream(data, writable: false);
            var file = await loader.ReadAsync(stream, label, true, token);
            Replace(command, path, digest, file, token);
            updated++;
        }
        foreach (string removed in existing.Keys)
        {
            token.ThrowIfCancellationRequested();
            Delete(command, removed);
        }
        command.CommandText = "SELECT COUNT(*) FROM chunks";
        int chunks = Convert.ToInt32(command.ExecuteScalar());
        token.ThrowIfCancellationRequested();
        transaction.Commit();
        return new IndexSummary(paths.Count, chunks, updated, existing.Count);
    }

    internal static async Task<byte[]> ReadAsync(string path, CancellationToken token)
    {
        LibraryFiles.ValidatePath(path);
        using var input = File.OpenRead(path);
        if (input.Length > FILE_LIMIT)
        {
            throw new InvalidDataException($"File too large for indexing: {Path.GetFileName(path)}.");
        }
        byte[] data = new byte[input.Length];
        await input.ReadExactlyAsync(data, token);
        return data;
    }

    private static void Delete(SqliteCommand command, string path)
    {
        command.Parameters.Clear();
        command.CommandText = "DELETE FROM files WHERE path=$path";
        command.Parameters.AddWithValue("$path", path);
        command.ExecuteNonQuery();
    }

    private static void Replace(SqliteCommand command, string path, string digest, Attachment file,
        CancellationToken token)
    {
        Delete(command, path);
        command.CommandText = "INSERT INTO files(path,digest,label) VALUES($path,$digest,$label)";
        command.Parameters.AddWithValue("$digest", digest);
        command.Parameters.AddWithValue("$label", file.Name);
        command.ExecuteNonQuery();
        command.CommandText = "INSERT INTO chunks(path,location,body) VALUES($path,$location,$body)";
        var location = command.Parameters.Add("$location", SqliteType.Text);
        var body = command.Parameters.Add("$body", SqliteType.Text);
        foreach (var passage in KnowledgeBase.Split(file, token))
        {
            location.Value = passage.Location;
            body.Value = passage.Text;
            command.ExecuteNonQuery();
        }
    }

    private const int LABEL_COLUMN = 2;
    private const int FILE_LIMIT = 2 * 1024 * 1024;
    private const int MAX_BYTES = 128 * FILE_LIMIT;
}
