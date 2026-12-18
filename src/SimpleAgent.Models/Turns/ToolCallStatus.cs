namespace SimpleAgent.Models.Turns;

/// <summary>Classifies reported tool outcomes for hosted searches and evaluation metrics.</summary>
public static class ToolCallStatus
{
    /// <summary>Returns whether the reported tool call failed or did not finish.</summary>
    /// <param name="status">The status as reported by the provider or local observer.</param>
    public static bool IsFailure(string status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return status is FAILED or INCOMPLETE;
    }

    private const string FAILED = "failed";
    private const string INCOMPLETE = "incomplete";
}
