namespace SimpleAgent.Hosting;

/// <summary>A user-maintained note in one local profile.</summary>
/// <param name="Id">Stable database identifier.</param>
/// <param name="Kind">Category selected by the user.</param>
/// <param name="Text">The text entered by the user.</param>
public sealed record MemoryNote(long Id, string Kind, string Text)
{
    /// <summary>Gets the categories accepted by the desktop and command line editors.</summary>
    public static IReadOnlyList<string> Kinds { get; } =
        Array.AsReadOnly<string>(["fact", "preference", "decision", "episode"]);

    /// <summary>Gets the local source and UTC timestamps, excluded from model input.</summary>
    public string Source { get; init; } = "Unknown (legacy note)";
}
