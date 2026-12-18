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
        return Task.FromResult<IReadOnlyList<ReadOnlyMemory<float>>>(Offline ? [] : texts.Select(Encode).ToArray());
    }

    private static ReadOnlyMemory<float> Encode(string text)
    {
        float[] vector = new float[_topics.Length + 1];
        for (int i = 0; i < _topics.Length; i++)
        {
            if (_topics[i].Any(term => text.Contains(term, StringComparison.OrdinalIgnoreCase)))
            {
                vector[i] = 1;
                return vector;
            }
        }
        vector[^1] = 1;
        return vector;
    }

    private static readonly string[][] _topics =
    [
        ["train", "railway"], ["hotel", "receipts"], ["production", "deployment"],
        ["team", "supervisor"], ["такси"], ["bread"]
    ];
}
