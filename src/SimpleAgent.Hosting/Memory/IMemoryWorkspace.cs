namespace SimpleAgent.Hosting;

/// <summary>Exposes explicit local editing operations to the user interfaces.</summary>
public interface IMemoryWorkspace : IMemoryStore
{
    /// <summary>Gets the selected profile, or null when recall is off.</summary>
    string? ActiveProfile { get; }

    /// <summary>Gets whether a local embedding provider is configured.</summary>
    bool SemanticEnabled { get; }

    /// <summary>Switches the active profile for this process only.</summary>
    /// <param name="profile">A validated name, or null to turn off recall.</param>
    void SelectProfile(string? profile);

    /// <summary>Lists the current profile's notes for local inspection.</summary>
    IReadOnlyList<MemoryNote> Notes();

    /// <summary>Finds related notes in the selected profile, retaining local IDs and provenance.</summary>
    /// <param name="question">User search text.</param>
    /// <param name="token">Cancels the search.</param>
    Task<IReadOnlyList<MemoryNote>> FindAsync(string question, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(question);
        token.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<MemoryNote>>(ActiveProfile is null
            ? [] : MemoryRanking.Rank(question, Notes()));
    }

    /// <summary>Commits a reviewed change only if the expected notes are still current.</summary>
    /// <param name="review">Snapshot and the proposed change.</param>
    /// <param name="keepBoth">Whether the user explicitly accepted potential conflicts.</param>
    long Save(MemoryReview review, bool keepBoth)
    {
        ArgumentNullException.ThrowIfNull(review);
        if (review.Conflict is not null && !keepBoth || ActiveProfile != review.Profile
            || !review.Snapshot.SequenceEqual(Notes()))
        {
            throw new InvalidOperationException("Review the current profile before saving.");
        }
        if (review.Original is { } original)
        {
            return Edit(original.Id, review.Text) ? original.Id : throw new InvalidOperationException("Note removed.");
        }
        return review.Proposal is { } suggestion ? Accept(suggestion) : Add(review.Kind, review.Text);
    }

    /// <summary>Records a user-approved suggestion with its local reference.</summary>
    /// <param name="suggestion">The reviewed candidate including the final category and text.</param>
    long Accept(MemorySuggestion suggestion) => throw new NotSupportedException();

    /// <summary>Replaces one note's text without changing its type or identity.</summary>
    /// <param name="id">Identifier of a note in this profile.</param>
    /// <param name="text">New text supplied by the user.</param>
    bool Edit(long id, string text);
}
