namespace SimpleAgent.Hosting;

/// <summary>Classifies execution failures independently of persistence and cancellation handling.</summary>
internal static class WorkFailurePolicy
{
    internal static WorkItem Apply(WorkItem item, Exception error, string phase, int start, bool timedOut)
    {
        bool review = item.Validate && (timedOut || !WorkValidation.HasBudget(item))
            && item.State != WorkState.Cancelled;
        if (!review && item.State == WorkState.Planning && phase == WorkFailure.STEP)
        {
            phase = WorkFailure.PLANNING;
        }
        return item with
        {
            State = review ? WorkState.NeedsReview : WorkState.Failed,
            Error = review ? "Budget exhausted" : timedOut ? "Time limit reached" : error.GetType().Name,
            Failure = WorkFailure.Describe(error, item, phase, start)
        };
    }
}
