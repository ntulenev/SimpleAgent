namespace SimpleAgent.Hosting;

/// <summary>Persistent state of a single multi-step task.</summary>
public enum WorkState
{
    /// <summary>The planner is producing a structured plan.</summary>
    Planning,
    /// <summary>A worker is executing the next incomplete step.</summary>
    Running,
    /// <summary>The worker will pause at the next step boundary.</summary>
    Pausing,
    /// <summary>The user may edit or resume the plan.</summary>
    Paused,
    /// <summary>An attempt stopped and requires an explicit retry.</summary>
    Failed,
    /// <summary>The task was permanently stopped.</summary>
    Cancelled,
    /// <summary>Every step has a durable result.</summary>
    Completed,
    /// <summary>A rejected draft is awaiting an explicit decision.</summary>
    NeedsReview,
    /// <summary>The current step requires user input before another model call.</summary>
    WaitingForInput
}
