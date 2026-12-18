using System.Numerics.Tensors;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using SimpleAgent.Abstractions;

namespace SealBot;

/// <summary>Scores bounded batches and retains only the strongest local semantic matches.</summary>
internal static class LibraryVectors
{
    internal static async Task<List<IndexedPassage>> SearchAsync(SqliteConnection db, string query,
        ILibraryEmbeddings service, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (service.Identity is not { } model || string.IsNullOrWhiteSpace(query))
        {
            return [];
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(TIMEOUT_SECONDS));
        try
        {
            var result = await service.GenerateAsync([query], deadline.Token);
            if (result.Count != 1)
            {
                return [];
            }
            return await RankAsync(db, service, model, result[0], deadline.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return [];
        }
    }

    private static async Task<List<IndexedPassage>> RankAsync(SqliteConnection db, ILibraryEmbeddings service,
        string model, ReadOnlyMemory<float> query, CancellationToken token)
    {
        var top = new PriorityQueue<IndexedPassage, (float Score, long Order)>();
        long last = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var batch = Read(db, model, last);
            if (batch.Count == 0)
            {
                break;
            }
            last = batch[^1].Item.Id;
            var missing = batch.Where(pair => pair.Bytes?.Length != query.Length * sizeof(float))
                .Select(pair => pair.Item).ToArray();
            if (missing.Length > 0)
            {
                var vectors = await service.GenerateAsync(missing.Select(row => row.Passage.Text).ToArray(), token);
                token.ThrowIfCancellationRequested();
                if (vectors.Count != missing.Length || vectors.Any(vector => vector.Length != query.Length))
                {
                    return [];
                }
                Save(db, model, missing, vectors);
                batch = Read(db, model, batch[0].Item.Id - 1);
            }
            foreach (var (item, bytes) in batch)
            {
                if (bytes?.Length != query.Length * sizeof(float))
                {
                    continue;
                }
                float score = TensorPrimitives.CosineSimilarity(query.Span, MemoryMarshal.Cast<byte, float>(bytes));
                if (float.IsFinite(score) && score >= service.Threshold)
                {
                    top.Enqueue(item, (score, -item.Id));
                    if (top.Count > LibraryDatabase.CANDIDATES)
                    {
                        top.Dequeue();
                    }
                }
            }
        }
        List<IndexedPassage> matches = [];
        while (top.TryDequeue(out var item, out _))
        {
            matches.Add(item);
        }
        matches.Reverse();
        return matches;
    }

    private static List<(IndexedPassage Item, byte[]? Bytes)> Read(SqliteConnection db, string model, long last)
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT c.id,c.path,f.digest,f.label,c.location,c.body,v.data FROM chunks c
            JOIN files f ON f.path=c.path LEFT JOIN vectors v ON v.chunk=c.id AND v.model=$model
            WHERE c.id > $last ORDER BY c.id LIMIT $limit
            """;
        command.Parameters.AddWithValue("$model", model);
        command.Parameters.AddWithValue("$last", last);
        command.Parameters.AddWithValue("$limit", BATCH_SIZE);
        using var rows = command.ExecuteReader();
        var result = new List<(IndexedPassage, byte[]?)>();
        while (rows.Read())
        {
            result.Add((LibraryDatabase.Read(rows), rows[VECTOR_COLUMN] as byte[]));
        }
        return result;
    }

    private static void Save(SqliteConnection db, string model, IndexedPassage[] items,
        IReadOnlyList<ReadOnlyMemory<float>> vectors)
    {
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT OR REPLACE INTO vectors(chunk,model,data) SELECT id,$model,$data FROM chunks WHERE id=$id
            """;
        command.Parameters.AddWithValue("$model", model);
        var id = command.Parameters.Add("$id", SqliteType.Integer);
        var data = command.Parameters.Add("$data", SqliteType.Blob);
        for (int i = 0; i < items.Length; i++)
        {
            id.Value = items[i].Id;
            data.Value = MemoryMarshal.AsBytes(vectors[i].Span).ToArray();
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    private const int VECTOR_COLUMN = 6;
    private const int BATCH_SIZE = 16;
    private const int TIMEOUT_SECONDS = 15;
}
