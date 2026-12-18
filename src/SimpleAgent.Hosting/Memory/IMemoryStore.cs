using SimpleAgent.Abstractions;

namespace SimpleAgent.Hosting;

/// <summary>Manages explicit notes in a single user-selected memory profile.</summary>
public interface IMemoryStore : IResearchMemory
{
    /// <summary>Stores an explicit note and returns its permanent identifier.</summary>
    /// <param name="kind">A category from MemoryNote.Kinds.</param>
    /// <param name="text">The note supplied by the user.</param>
    long Add(string kind, string text);

    /// <summary>Lists matching entries with the most recent first.</summary>
    /// <param name="query">An optional literal substring, or null to list all entries.</param>
    IReadOnlyList<string> List(string? query);

    /// <summary>Removes one entry from this profile.</summary>
    /// <param name="id">The identifier returned by the add operation.</param>
    bool Forget(long id);
}
