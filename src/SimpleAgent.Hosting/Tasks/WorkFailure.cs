using SimpleAgent.Models.Runs;

namespace SimpleAgent.Hosting;

/// <summary>Content-free location and category of the last failed task attempt.</summary>
/// <param name="Phase">Input, planning or step execution.</param>
/// <param name="Step">One-based step, including the failing parallel branch when known.</param>
/// <param name="Request">Last request of that phase and step in this attempt, if one was sent.</param>
/// <param name="Code">Stable category independent of exception messages.</param>
/// <param name="Unresolved">Number of outstanding checkpoints at the point of failure.</param>
public sealed record WorkFailure(string Phase, int Step, int? Request, string Code, int Unresolved)
{
    internal static WorkFailure Interrupted(WorkItem item) =>
        new(item.State == WorkState.Planning ? PLANNING : STEP, item.Results.Length + 1,
            null, WorkFailureCodes.INTERRUPTED, 0);

    internal static WorkFailure Describe(Exception error, WorkItem item, string phase, int start)
    {
        int step = error.Data[typeof(WorkFailure)] is int branch ? branch : item.Results.Length + 1;
        var last = item.Timeline.LastOrDefault(row => row.Number > start && row.Step == step
            && row.Planning == (phase == PLANNING));
        if (phase == PLANNING && last?.PlanIssue is { } issue)
        {
            return new(phase, issue.Step ?? step, last.Number, issue.Code, 0);
        }
        int pending = error.Data[typeof(TaskCheckpoint)] is int count ? count : 0;
        string code = error switch
        {
            _ when pending > 0 => WorkFailureCodes.UNRESOLVED_CHECKPOINT,
            _ when item.MissingUsage => WorkFailureCodes.MISSING_USAGE,
            TimeoutException or OperationCanceledException => WorkFailureCodes.TIMEOUT,
            HttpRequestException => WorkFailureCodes.TRANSPORT,
            _ when phase == INPUT => WorkFailureCodes.INPUT_FAILURE,
            _ when phase == PLANNING && error is System.Text.Json.JsonException
                or ArgumentException or InvalidDataException => WorkPlanIssueCodes.INVALID_PLAN,
            InvalidDataException => WorkFailureCodes.INVALID_DATA,
            _ => WorkFailureCodes.EXECUTION_FAILURE
        };
        return new(phase, step, last?.Number, code, pending);
    }

    internal const string INPUT = "input";
    internal const string PLANNING = "planning";
    internal const string STEP = "step";
}
