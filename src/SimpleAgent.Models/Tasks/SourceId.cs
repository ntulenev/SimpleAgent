namespace SimpleAgent.Models.Tasks;

/// <summary>Identifies an observed source within one task.</summary>
public sealed record SourceId
{
    /// <summary>Reads a saved observed source reference.</summary>
    /// <param name="value">Canonical step and ordinal prefixed by S.</param>
    public SourceId(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Value = EvidenceReference.Valid(value, PREFIX) ? value
            : throw new ArgumentException("Expected an observed source reference.", nameof(value));
    }

    /// <summary>Builds a reference for a newly committed observed source.</summary>
    /// <param name="step">One-based step in the plan.</param>
    /// <param name="ordinal">One-based position within this step.</param>
    public static SourceId Create(int step, int ordinal) =>
        new(FormattableString.Invariant($"{PREFIX}{step}.{ordinal}"));

    /// <summary>Gets the stable text used by task checkpoints and prompts.</summary>
    public string Value { get; }

    private const char PREFIX = 'S';
}
