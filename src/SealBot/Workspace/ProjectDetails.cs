using System.Collections.Immutable;

namespace SealBot;

/// <summary>Holds the user's explicitly saved project context, separate from profile memory.</summary>
internal sealed record ProjectDetails
{
    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(Memory);
        if (Entries.IsDefault || Entries.Length > MAX_ENTRIES || Entries.Any(item => item is null)
            || Entries.DistinctBy(item => item.Id).Count() != Entries.Length)
        {
            throw new ArgumentException("The notebook must have up to 200 distinct entries.");
        }
        foreach (var item in Entries)
        {
            item.Validate();
        }
        if (Memory.Length > MAX_MEMORY)
        {
            throw new ArgumentException("Project memory exceeds the allowed length.");
        }
    }

    public string Memory { get; init; } = string.Empty;

    public ImmutableArray<NotebookEntry> Entries { get; init; } = [];

    private const int MAX_ENTRIES = 200;
    internal const int MAX_MEMORY = 2000;
}
