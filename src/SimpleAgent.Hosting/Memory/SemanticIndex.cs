using System.ClientModel;
using System.Numerics.Tensors;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace SimpleAgent.Hosting;

/// <summary>Ranks a bounded profile by cosine similarity, caching only local note embeddings in SQLite.</summary>
internal sealed class SemanticIndex : ISemanticIndex
{
    internal SemanticIndex(IOptions<MemoryOptions> options, IEmbeddingGenerator<string, Embedding<float>> generator)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(generator);
        _options = options.Value;
        _model = $"{_options.MemoryEmbeddingEndpoint}#{_options.MemoryEmbeddingModel}";
        _generator = generator;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<long, float>> SearchAsync(string profile,
        IReadOnlyList<MemoryNote> notes, string question, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(question);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(TIMEOUT_SECONDS));
        try
        {
            var query = (await GenerateAsync([question], deadline.Token))[0].Vector;
            var cached = Read(profile, query.Length);
            var pending = notes.Where(note => !cached.ContainsKey(note.Id));
            foreach (var batch in pending.Chunk(BATCH_SIZE))
            {
                var response = await GenerateAsync(batch.Select(note => note.Text).ToArray(), deadline.Token);
                if (response.Any(embedding => embedding.Vector.Length != query.Length))
                {
                    throw new InvalidDataException("Local embedding dimensions changed.");
                }
                deadline.Token.ThrowIfCancellationRequested();
                for (int i = 0; i < batch.Length; i++)
                {
                    cached[batch[i].Id] = response[i].Vector.ToArray();
                }
                Save(profile, batch, cached);
            }
            var matches = new Dictionary<long, float>();
            foreach (var note in notes)
            {
                deadline.Token.ThrowIfCancellationRequested();
                float similarity = TensorPrimitives.CosineSimilarity(query.Span, cached[note.Id]);
                if (float.IsFinite(similarity) && similarity >= _options.MemoryMinSimilarity)
                {
                    matches.Add(note.Id, Math.Min(1, similarity));
                }
            }
            return matches;
        }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is ClientResultException
            or HttpRequestException or OperationCanceledException or JsonException or FormatException
            or InvalidDataException or TimeoutException)
        {
            System.Diagnostics.Activity.Current?.SetTag("agent.memory.fallback", true);
            return new Dictionary<long, float>();
        }
    }

    private async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(string[] inputs, CancellationToken token)
    {
        var result = await _generator.GenerateAsync(inputs, cancellationToken: token);
        if (result.Count != inputs.Length || result.Any(item => item.Vector.Length is 0 or > MAX_DIMENSIONS
            || !float.IsFinite(TensorPrimitives.Norm(item.Vector.Span))
                || TensorPrimitives.Norm(item.Vector.Span) == 0))
        {
            throw new InvalidDataException("Invalid local embedding response.");
        }
        return result;
    }

    private Dictionary<long, float[]> Read(string profile, int dimensions) =>
        MemoryDatabase.Execute(_options, profile, command =>
        {
            command.CommandText = """
                SELECT n.id, e.vector FROM notes n INNER JOIN note_embeddings e ON n.id=e.note_id
                WHERE n.profile=$profile AND e.model=$model AND length(e.vector)=$bytes
                """;
            command.Parameters.AddWithValue("$model", _model);
            command.Parameters.AddWithValue("$bytes", dimensions * sizeof(float));
            using var reader = command.ExecuteReader();
            var results = new Dictionary<long, float[]>();
            while (reader.Read())
            {
                results.Add(reader.GetInt64(0), MemoryMarshal.Cast<byte, float>((byte[])reader[1]).ToArray());
            }
            return results;
        });

    private void Save(string profile, MemoryNote[] batch, Dictionary<long, float[]> vectors) =>
        MemoryDatabase.Execute(_options, profile, command =>
        {
            using var transaction = command.Connection!.BeginTransaction();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT OR REPLACE INTO note_embeddings(note_id,model,vector)
                SELECT id,$model,$vector FROM notes WHERE profile=$profile AND id=$id AND body=$text
                """;
            command.Parameters.AddWithValue("$model", _model);
            var id = command.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Integer);
            var text = command.Parameters.Add("$text", Microsoft.Data.Sqlite.SqliteType.Text);
            var vector = command.Parameters.Add("$vector", Microsoft.Data.Sqlite.SqliteType.Blob);
            foreach (var note in batch)
            {
                id.Value = note.Id;
                text.Value = note.Text;
                vector.Value = MemoryMarshal.AsBytes(vectors[note.Id].AsSpan()).ToArray();
                command.ExecuteNonQuery();
            }
            transaction.Commit();
            return batch.Length;
        });

    private const int BATCH_SIZE = 16;
    private const int TIMEOUT_SECONDS = 15;
    private const int MAX_DIMENSIONS = 8192;
    private readonly MemoryOptions _options;
    private readonly string _model;
    private readonly IEmbeddingGenerator<string, Embedding<float>> _generator;
}
