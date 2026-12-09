namespace SimpleAgent.Models.Turns;

/// <summary>Identifies one tool call using the provider's opaque identifier.</summary>
public sealed record ToolCallId
{
    /// <summary>Preserves the identifier exactly as supplied by the provider.</summary>
    /// <param name="value">The nonblank tool call identifier.</param>
    public ToolCallId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    /// <summary>Gets the wire representation.</summary>
    public string Value { get; }
}
