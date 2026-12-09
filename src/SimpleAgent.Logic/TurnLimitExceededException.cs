namespace SimpleAgent.Logic;

/// <summary>Indicates that one task exhausted its turn allowance before producing a final answer.</summary>
public sealed class TurnLimitExceededException : InvalidOperationException
{
    /// <summary>Reports the exhausted per-task budget.</summary>
    /// <param name="maxTurns">The maximum number of model turns for the task.</param>
    public TurnLimitExceededException(int maxTurns)
        : base($"Model turn limit reached ({maxTurns}) before a final answer.")
    {
    }
}
