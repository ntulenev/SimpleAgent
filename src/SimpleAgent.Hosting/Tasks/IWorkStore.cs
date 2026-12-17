namespace SimpleAgent.Hosting;

/// <summary>Serializes state changes in SQLite and excludes duplicate executors across processes.</summary>
public interface IWorkStore
{
    /// <summary>Recovers interrupted runs and lists tasks by last update.</summary>
    IReadOnlyList<WorkItem> List();

    /// <summary>Lists readable snapshots together with any names excluded by decoding errors.</summary>
    WorkListing Inspect() => new([.. List()], []);

    /// <summary>Reads task state and pauses interrupted runs without a live executor.</summary>
    /// <param name="name">The local task name.</param>
    WorkItem Get(string name);

    /// <summary>Asks an active executor to stop after the current step.</summary>
    /// <param name="name">The local task name.</param>
    WorkItem Pause(string name);

    /// <summary>Stops a task permanently and rejects subsequent step commits.</summary>
    /// <param name="name">The local task name.</param>
    WorkItem Cancel(string name);

    /// <summary>Cancels a reviewed revision or its active attempt.</summary>
    /// <param name="snapshot">Task shown to the user.</param>
    WorkItem Cancel(WorkItem snapshot) =>
        throw new NotSupportedException("The store cannot verify the reviewed task.");

    /// <summary>Replaces pending instructions while retaining the committed prefix.</summary>
    /// <param name="name">The local task name.</param>
    /// <param name="pending">All remaining steps, in their new order.</param>
    WorkItem Edit(string name, IEnumerable<string> pending);

    /// <summary>Replaces pending steps only if the displayed revision is still current.</summary>
    /// <param name="snapshot">Task originally displayed in the editor.</param>
    /// <param name="pending">Replacement instructions in execution order.</param>
    WorkItem Edit(WorkItem snapshot, IEnumerable<string> pending) =>
        throw new NotSupportedException("This store does not support conditional edits.");

    /// <summary>Answers the displayed question offline and leaves the task paused.</summary>
    /// <param name="snapshot">Displayed task including the pending question.</param>
    /// <param name="answer">User decision to include on the next explicit resume.</param>
    WorkItem Answer(WorkItem snapshot, string answer) =>
        throw new NotSupportedException("This store does not support task questions.");

    /// <summary>Records a one-use decision for the matching live MCP request.</summary>
    /// <param name="name">Task holding the request.</param>
    /// <param name="id">Identifier shown with the arguments.</param>
    /// <param name="approve">Whether to permit this exact call.</param>
    WorkItem Decide(string name, Guid id, bool approve) =>
        throw new NotSupportedException("The store has no pending approvals.");

    /// <summary>Schedules an isolated copy of a reviewed plan.</summary>
    /// <param name="schedule">UTC trigger for the selected template.</param>
    void Schedule(WorkSchedule schedule);

    /// <summary>Schedules only the reviewed revision of the selected plan.</summary>
    /// <param name="schedule">Requested trigger for the reviewed plan.</param>
    /// <param name="snapshot">Snapshot presented for confirmation.</param>
    void Schedule(WorkSchedule schedule, WorkItem snapshot) =>
        throw new NotSupportedException("The store cannot verify the reviewed plan.");

    /// <summary>Returns upcoming schedule entries in due order.</summary>
    IReadOnlyList<WorkSchedule> Schedules();

    /// <summary>Lists usable triggers and reports names of unreadable schedule entries.</summary>
    ScheduleListing InspectSchedules() => new([.. Schedules()], []);

    /// <summary>Removes future runs without interrupting an active instance.</summary>
    /// <param name="name">Name of the scheduled template.</param>
    void Unschedule(string name);

    /// <summary>Removes only the reviewed occurrence of the current trigger.</summary>
    /// <param name="snapshot">Trigger shown to the user.</param>
    void Unschedule(WorkSchedule snapshot) =>
        throw new NotSupportedException("The store cannot verify the reviewed schedule.");
}
