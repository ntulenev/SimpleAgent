namespace SimpleAgent.Models.Turns;

/// <summary>Identifies one model response using the provider's opaque identifier.</summary>
public sealed record ResponseId
{
    /// <summary>Preserves the identifier exactly as supplied by the provider.</summary>
    /// <param name="value">The nonblank model response identifier.</param>
    public ResponseId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    /// <summary>Gets the wire representation.</summary>
    public string Value { get; }
}
