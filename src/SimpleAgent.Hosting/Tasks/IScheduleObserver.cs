namespace SimpleAgent.Hosting;

/// <summary>Receives worker status changes independently of task execution.</summary>
internal interface IScheduleObserver
{
    /// <summary>Reports that the queue has reserved a run.</summary>
    /// <param name="name">Name of the new run.</param>
    /// <param name="template">Scheduled plan that created this run.</param>
    void Started(string name, string? template);

    /// <summary>Requests a decision for a pending operation.</summary>
    /// <param name="name">Run waiting for approval.</param>
    void ApprovalRequired(string name);

    /// <summary>Reports the persisted outcome after settling the reservation.</summary>
    /// <param name="name">Name of the run.</param>
    /// <param name="state">Final state of this attempt.</param>
    /// <param name="requests">Number of requests charged.</param>
    void Finished(string name, WorkState state, int requests);

    /// <summary>Reports a failed dispatch without exposing task details.</summary>
    /// <param name="category">Type of the failure.</param>
    void Failed(string category);
}
