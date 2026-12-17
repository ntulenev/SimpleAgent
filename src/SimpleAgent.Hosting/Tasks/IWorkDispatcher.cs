namespace SimpleAgent.Hosting;

/// <summary>Claims compatible runs atomically with trigger advancement and quota reservation.</summary>
internal interface IWorkDispatcher
{
    /// <summary>Checks for a candidate before requesting account information.</summary>
    /// <param name="now">Current time.</param>
    /// <param name="target">Capabilities of the worker.</param>
    bool HasDue(DateTimeOffset now, ScheduleTarget target);

    /// <summary>Claims the next eligible run if quota permits.</summary>
    /// <param name="now">Current time.</param>
    /// <param name="target">Optional worker capabilities.</param>
    WorkItem? Take(DateTimeOffset now, ScheduleTarget? target = null);

    /// <summary>Replaces reserved capacity with actual usage.</summary>
    /// <param name="result">Final run snapshot.</param>
    void Settle(WorkItem result);
}
