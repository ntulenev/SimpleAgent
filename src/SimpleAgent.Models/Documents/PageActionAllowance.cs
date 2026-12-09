namespace SimpleAgent.Models.Documents;

/// <summary>Counts attempted control changes across visits to one page in a task.</summary>
public sealed class PageActionAllowance
{
    /// <summary>Rejects an oversized batch before any of its controls can change.</summary>
    /// <param name="count">The number of actions requested together.</param>
    public void CheckBatch(int count)
    {
        if (count < 0 || count > PageAction.LIMIT - Used)
        {
            throw new InvalidDataException($"Page has {Used}/{PageAction.LIMIT} actions used. Request fewer actions.");
        }
    }

    /// <summary>Charges one attempt immediately before the browser operates the control.</summary>
    public void StartAction()
    {
        CheckBatch(1);
        Used++;
    }

    /// <summary>Gets the number of attempted actions.</summary>
    public int Used { get; private set; }
}
