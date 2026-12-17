using SimpleAgent.Hosting;

namespace SimpleAgent.Logic;

/// <summary>Applies state changes and reconciles late receipts without storage or transport dependencies.</summary>
internal static class TaskTransitions
{
    internal static T Accept<T>(T item, string answer) where T : WorkSnapshot
    {
        var results = item.Results.Add(answer);
        return item with
        {
            Results = results,
            State = results.Length == item.Steps.Length ? WorkState.Completed : WorkState.Running,
            Error = null
        };
    }

    internal static T Reject<T>(T item, WorkDecision decision) where T : WorkSnapshot => item with
    {
        Error = decision.Reason,
        Rejections = item.Rejections + 1,
        Repairs = item.Repairs + (decision.Action == WorkAction.Repair ? 1 : 0),
        State = decision.Action switch
        {
            WorkAction.Repair => WorkState.Running,
            WorkAction.Replan => WorkState.Planning,
            _ => WorkState.NeedsReview
        }
    };

    internal static T Commit<T>(T saved, T next, bool boundary, int? settlement, TimeSpan elapsed)
        where T : WorkSnapshot
    {
        if (saved.State == WorkState.Completed)
        {
            return saved;
        }
        if (saved.State == WorkState.Cancelled)
        {
            // In-flight requests can still report usage. Never accept a step or another reservation here.
            if (settlement is not { } slot || slot >= saved.Timeline.Length
                || saved.Timeline[slot].Duration.HasValue
                || saved.Timeline[slot].Number != next.Timeline[slot].Number)
            {
                return saved;
            }
            var receipt = next.Timeline[slot];
            return saved with
            {
                Timeline = saved.Timeline.SetItem(slot, receipt),
                Tokens = receipt.Total is >= 0 ? checked(saved.Tokens + receipt.Total.Value) : saved.Tokens,
                MissingUsage = saved.MissingUsage || receipt.Total is null or < 0,
                Tools = checked(saved.Tools + receipt.Tools),
                Elapsed = elapsed
            };
        }
        var state = saved.State == WorkState.Pausing && next.IsActive
            ? boundary ? WorkState.Paused : WorkState.Pausing : next.State;
        return next with { State = state, Elapsed = elapsed };
    }
}
