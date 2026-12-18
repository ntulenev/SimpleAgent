using SimpleAgent.Abstractions;

namespace SealBot.Tests;

internal sealed class LibraryEmbeddingFixture : ILibraryEmbeddings
{
    public string? Identity => "offline";
    public float Threshold => 0.65f;
    internal bool Offline { get; set; }
    internal int Inputs { get; private set; }

    public Task<IReadOnlyList<ReadOnlyMemory<float>>> GenerateAsync(IReadOnlyList<string> texts,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Inputs += texts.Count;
        return Task.FromResult<IReadOnlyList<ReadOnlyMemory<float>>>(Offline ? [] : texts.Select(text =>
            new ReadOnlyMemory<float>(text.Contains("railway") || text.Contains("train")
                ? new float[] { 1, 0 } : new float[] { 0, 1 })).ToArray());
    }
}
