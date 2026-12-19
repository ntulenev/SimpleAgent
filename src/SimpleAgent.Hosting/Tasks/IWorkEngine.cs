namespace SimpleAgent.Hosting;

/// <summary>Runs a saved research plan with a fresh harness session for each pending step.</summary>
public interface IWorkEngine
{
    /// <summary>Gets specialist overrides to display before sending research data.</summary>
    IReadOnlyList<AgentRoute> ConfiguredRoutes => [];

    /// <summary>Claims a compatible scheduled task. Engines without scheduling return no work.</summary>
    /// <param name="now">The UTC dispatch time.</param>
    /// <param name="token">Cancels the account check before a claim.</param>
    ValueTask<WorkItem?> ClaimAsync(DateTimeOffset now, CancellationToken token) =>
        ValueTask.FromResult<WorkItem?>(null);

    /// <summary>Settles a reservation issued by this engine after execution.</summary>
    /// <param name="result">The final stored task state.</param>
    void Settle(WorkItem result) => throw new NotSupportedException("This engine does not issue reservations.");

    internal ValueTask<ScheduleTarget?> ScheduleTargetAsync(DateTimeOffset now, CancellationToken token) =>
        ValueTask.FromResult<ScheduleTarget?>(null);

    internal Task<WorkItem> BindAccountAsync(string name, CancellationToken token) =>
        throw new NotSupportedException();

    /// <summary>Creates a new task, optionally pausing for review immediately after planning.</summary>
    /// <param name="name">Unique task name.</param>
    /// <param name="goal">User instructions.</param>
    /// <param name="files">Selected local inputs.</param>
    /// <param name="web">Whether to permit web tools subject to host policy.</param>
    /// <param name="planOnly">Pause after producing the plan.</param>
    /// <param name="progress">Receives committed snapshots.</param>
    /// <param name="token">Pauses execution on cancellation.</param>
    Task<WorkItem> StartAsync(string name, string goal, string[] files, bool web, bool planOnly,
        Action<WorkItem>? progress, CancellationToken token);

    /// <summary>Starts a task requiring a source check before each step is committed.</summary>
    /// <param name="name">Unique task name.</param>
    /// <param name="goal">User instructions.</param>
    /// <param name="files">Selected local inputs.</param>
    /// <param name="web">Whether web reads are allowed by the user.</param>
    /// <param name="planOnly">Stop for review after planning.</param>
    /// <param name="progress">Receives committed snapshots.</param>
    /// <param name="token">Cancels execution.</param>
    Task<WorkItem> StartValidatedAsync(string name, string goal, string[] files, bool web, bool planOnly,
        Action<WorkItem>? progress, CancellationToken token) =>
        throw new NotSupportedException("This engine does not support task validation.");

    /// <summary>Starts a task with explicit resources and permissions.</summary>
    /// <param name="name">Local name.</param>
    /// <param name="goal">Research goal.</param>
    /// <param name="setup">Selections for this task only.</param>
    /// <param name="progress">Receives committed snapshots.</param>
    /// <param name="token">Cancels execution.</param>
    Task<WorkItem> CreateAsync(string name, string goal, WorkSetup setup,
        Action<WorkItem>? progress, CancellationToken token) =>
        throw new NotSupportedException("Task resources are unavailable.");

    /// <summary>Continues or replans only the displayed revision.</summary>
    /// <param name="snapshot">Task selected by the user.</param>
    /// <param name="replan">Replace pending steps for review.</param>
    /// <param name="progress">Receives committed snapshots.</param>
    /// <param name="token">Pauses execution on cancellation.</param>
    Task<WorkItem> ResumeReviewedAsync(WorkItem snapshot, bool replan, Action<WorkItem>? progress,
        CancellationToken token) => throw new NotSupportedException("The engine cannot verify the reviewed plan.");

    /// <summary>Regenerates only pending steps and pauses for human review.</summary>
    /// <param name="name">Name of a paused or failed task.</param>
    /// <param name="progress">Receives committed snapshots.</param>
    /// <param name="token">Cancels the planner request.</param>
    Task<WorkItem> ReplanAsync(string name, Action<WorkItem>? progress, CancellationToken token);

    /// <summary>Continues a paused or interrupted task, or explicitly retries a failed attempt.</summary>
    /// <param name="name">Saved task name.</param>
    /// <param name="retry">Require a failed task instead of a paused task.</param>
    /// <param name="progress">Receives committed snapshots.</param>
    /// <param name="token">Pauses execution on cancellation.</param>
    Task<WorkItem> ContinueAsync(string name, bool retry, Action<WorkItem>? progress,
        CancellationToken token);
}
