namespace SimpleAgent.Hosting;

/// <summary>Ranks profile notes against a question using the configured local embedding model.</summary>
internal interface ISemanticIndex
{
    /// <summary>Returns relevance scores keyed by note identifier.</summary>
    /// <param name="profile">Active profile.</param>
    /// <param name="notes">Candidate notes from this profile.</param>
    /// <param name="question">Query used for semantic matching.</param>
    /// <param name="token">Cancels embedding and ranking.</param>
    Task<IReadOnlyDictionary<long, float>> SearchAsync(string profile,
        IReadOnlyList<MemoryNote> notes, string question, CancellationToken token);
}
