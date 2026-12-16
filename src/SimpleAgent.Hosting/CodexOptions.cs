namespace SimpleAgent.Hosting;

/// <summary>Optional selections for the subscription transport. Omitted values use the Codex defaults.</summary>
internal sealed class CodexOptions
{
    /// <summary>Gets the model requested for the initial conversation.</summary>
    public string? CodexModel { get; init; }

    /// <summary>Gets the requested reasoning effort for this model.</summary>
    public string? CodexEffort { get; init; }
}
