namespace SimpleAgent.Models.Tasks;

/// <summary>Identifies a verified fact within one task.</summary>
public sealed record FactId
{
    /// <summary>Reads a saved verified fact reference.</summary>
    /// <param name="value">Canonical step and ordinal prefixed by F.</param>
    public FactId(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Value = EvidenceReference.Valid(value, PREFIX) ? value
            : throw new ArgumentException("Expected a verified fact reference.", nameof(value));
    }

    /// <summary>Builds a reference for a newly committed verified fact.</summary>
    /// <param name="step">One-based step in the plan.</param>
    /// <param name="ordinal">One-based position within this step.</param>
    public static FactId Create(int step, int ordinal) =>
        new(FormattableString.Invariant($"{PREFIX}{step}.{ordinal}"));

    /// <summary>Reads a candidate reference supplied by a planner or worker.</summary>
    /// <param name="value">Untrusted reference text.</param>
    public static FactId? ParseOrNull(string? value) =>
        EvidenceReference.Valid(value, PREFIX) ? new FactId(value!) : null;

    /// <summary>Gets the stable text used by task checkpoints and prompts.</summary>
    public string Value { get; }

    private const char PREFIX = 'F';
}
