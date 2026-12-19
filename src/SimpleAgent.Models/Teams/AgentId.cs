namespace SimpleAgent.Models.Teams;

/// <summary>Identifies one specialist slot within a reviewed research plan.</summary>
public sealed record AgentId
{
    /// <summary>Creates a one-based specialist identifier.</summary>
    /// <param name="step">Step in the owning task.</param>
    public AgentId(int step)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(step);
        Step = step;
    }

    /// <summary>Gets the one-based plan position.</summary>
    public int Step { get; }
}
