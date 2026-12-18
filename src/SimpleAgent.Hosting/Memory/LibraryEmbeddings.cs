using System.ClientModel;
using System.Numerics.Tensors;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;

namespace SimpleAgent.Hosting;

/// <summary>Uses the shared loopback client for library vectors without touching memory profiles.</summary>
internal sealed class LibraryEmbeddings : ILibraryEmbeddings
{
    internal LibraryEmbeddings(IOptions<MemoryOptions> settings,
        IEmbeddingGenerator<string, Embedding<float>>? generator)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var options = settings.Value;
        Identity = generator is null ? null : $"{options.MemoryEmbeddingEndpoint}#{options.MemoryEmbeddingModel}";
        Threshold = options.MemoryMinSimilarity;
        _generator = generator;
    }

    /// <inheritdoc/>
    public string? Identity { get; }

    /// <inheritdoc/>
    public float Threshold { get; }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<ReadOnlyMemory<float>>> GenerateAsync(IReadOnlyList<string> texts,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(texts);
        token.ThrowIfCancellationRequested();
        if (_generator is null)
        {
            return [];
        }
        try
        {
            var vectors = await _generator.GenerateAsync(texts, cancellationToken: token);
            if (vectors.Count != texts.Count || vectors.Any(item => item.Vector.Length is 0 or > MAX_DIMENSIONS
                || !float.IsFinite(TensorPrimitives.Norm(item.Vector.Span))
                || TensorPrimitives.Norm(item.Vector.Span) == 0))
            {
                return [];
            }
            return vectors.Select(item => item.Vector).ToArray();
        }
        catch (Exception ex) when (ex is ClientResultException or HttpRequestException or JsonException
            or InvalidDataException or FormatException or TimeoutException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            return [];
        }
    }

    private const int MAX_DIMENSIONS = 8192;
    private readonly IEmbeddingGenerator<string, Embedding<float>>? _generator;
}
