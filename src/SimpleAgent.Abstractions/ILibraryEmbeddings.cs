namespace SimpleAgent.Abstractions;

/// <summary>Provides optional local vectors for explicitly indexed document libraries.</summary>
public interface ILibraryEmbeddings
{
    /// <summary>Gets the endpoint and model cache identity, or null when disabled.</summary>
    string? Identity { get; }

    /// <summary>Gets the minimum cosine similarity for accepting a passage.</summary>
    float Threshold { get; }

    /// <summary>Embeds one small batch or returns an empty result if the service is unavailable.</summary>
    /// <param name="texts">Approved query or document text.</param>
    /// <param name="token">Cancels local inference.</param>
    Task<IReadOnlyList<ReadOnlyMemory<float>>> GenerateAsync(IReadOnlyList<string> texts, CancellationToken token);
}
