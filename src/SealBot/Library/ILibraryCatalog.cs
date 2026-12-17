using System.Collections.Immutable;
namespace SealBot;

/// <summary>Stores local library selections independently of their editor.</summary>
internal interface ILibraryCatalog
{
    /// <summary>Reads all validated selections.</summary>
    ImmutableArray<LibraryEntry> Read();

    /// <summary>Writes a new selection or replaces an existing one.</summary>
    /// <param name="entry">Selection to persist.</param>
    /// <param name="previous">Original name when editing an entry.</param>
    /// <param name="token">Cancels the write.</param>
    Task<ImmutableArray<LibraryEntry>> SaveAsync(LibraryEntry entry, string? previous, CancellationToken token);

    /// <summary>Removes a selection while retaining the source documents.</summary>
    /// <param name="name">Name of the selection.</param>
    /// <param name="token">Cancels the write.</param>
    Task<ImmutableArray<LibraryEntry>> DeleteAsync(string name, CancellationToken token);
}
