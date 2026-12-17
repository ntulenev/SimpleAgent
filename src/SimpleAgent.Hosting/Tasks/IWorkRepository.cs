namespace SimpleAgent.Hosting;

/// <summary>Reads committed task snapshots and applies atomic changes without executor recovery.</summary>
internal interface IWorkRepository
{
    /// <summary>Reads one committed snapshot without acquiring an execution lease.</summary>
    /// <param name="name">Task to read.</param>
    WorkItem Read(string name);

    /// <summary>Lists snapshots and decoding failures without changing task state.</summary>
    WorkListing ReadAll();

    /// <summary>Inserts a previously unused name.</summary>
    /// <param name="item">Initial state.</param>
    WorkItem Create(WorkItem item);

    /// <summary>Commits a transition against the latest snapshot.</summary>
    /// <param name="name">Task to update.</param>
    /// <param name="change">Transition to run inside the write transaction.</param>
    WorkItem Change(string name, Func<WorkItem, WorkItem> change);
}
