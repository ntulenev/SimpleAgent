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

    /// <summary>Records a user-approved suggestion with its local reference.</summary>
    /// <param name="suggestion">The reviewed candidate including the final category and text.</param>
    long Accept(MemorySuggestion suggestion) => throw new NotSupportedException();

    /// <summary>Replaces one note's text without changing its type or identity.</summary>
    /// <param name="id">Identifier of a note in this profile.</param>
    /// <param name="text">New text supplied by the user.</param>
    bool Edit(long id, string text);
}
