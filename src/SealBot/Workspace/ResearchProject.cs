using System.Collections.Immutable;

namespace SealBot;

/// <summary>A named, revisioned set of conversations belonging to one history owner.</summary>
/// <param name="Id">Stable project identity.</param>
/// <param name="Name">User-selected name.</param>
/// <param name="Revision">Current storage revision or zero for a new project.</param>
internal sealed record ResearchProject(ProjectId Id, string Name, long Revision)
{
    internal static ResearchProject Create(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new ResearchProject(new ProjectId(Guid.NewGuid()), name.Trim(), 0);
    }

    internal void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Name);
        Details.Validate();
        if (Name.Length > MAX_NAME || Name.Any(char.IsControl) || Id.Value == Guid.Empty || Revision < 0)
        {
            throw new ArgumentException("Choose a short project name on one line.");
        }
    }

    internal ProjectDetails Details { get; init; } = new();

    internal ImmutableArray<ChatHeader> Chats { get; init; } = [];

    public string Label => Name;
    public string Caption => $"{Name}  ·  {Chats.Length} chats";

    internal const int MAX_NAME = 80;
}
