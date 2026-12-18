namespace SimpleAgent.Models.Runs;

/// <summary>Describes the visible portion of a single research request after local eviction.</summary>
/// <param name="Input">Estimated tokens for messages, instructions and tools.</param>
/// <param name="Reserve">Output space reserved by the client.</param>
/// <param name="Window">Configured request limit, when known.</param>
/// <param name="Removed">Number of locally evicted messages.</param>
/// <param name="RemoteHistory">Whether additional conversation state can reside at the provider.</param>
public readonly record struct ContextBudget(long Input, int Reserve, int? Window, int Removed, bool RemoteHistory)
{
    /// <summary>Gets the visible request estimate including reserved output.</summary>
    public long Required => Input + Reserve;

    /// <summary>Gets the estimated fraction of the configured window, including any overflow.</summary>
    public double? Fraction => Window is > 0 ? (double)Required / Window.Value : null;

    /// <summary>Gets the remaining visible capacity, negative when the request cannot fit.</summary>
    public long? Remaining => Window - Required;
}
