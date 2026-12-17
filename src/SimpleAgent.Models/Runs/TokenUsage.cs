namespace SimpleAgent.Models.Runs;

/// <summary>Checks reported token counts without assuming a provider supplies a breakdown.</summary>
/// <param name="Input">Reported prompt tokens, when available.</param>
/// <param name="Output">Reported generated tokens, when available.</param>
/// <param name="Total">The provider's combined count.</param>
public readonly record struct TokenUsage(long? Input, long? Output, long? Total)
{
    /// <summary>Gets whether the total can be charged against the remaining budget.</summary>
    public bool CanCharge => Total is >= 0 && Input is not < 0 && Output is not < 0
        && !(Input > Total || Output > Total)
        && (Input is null || Output is null || Total - Input == Output);
}
