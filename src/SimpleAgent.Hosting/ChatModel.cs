namespace SimpleAgent.Hosting;

/// <summary>A Codex model available in the selection menu.</summary>
/// <param name="Id">Model identifier sent with each turn.</param>
/// <param name="Name">Display name.</param>
/// <param name="Default">Whether the server selects this model by default.</param>
internal sealed record ChatModel(string Id, string Name, bool Default)
{
    internal System.Collections.Immutable.ImmutableArray<string> Efforts { get; init; } = [];
    internal string? DefaultEffort { get; init; }
}
