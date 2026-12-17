using SimpleAgent.Logic;
using SimpleAgent.Models.Runs;

namespace SimpleAgent.Hosting;

/// <summary>Computes task transitions from immutable snapshots without storage or provider calls.</summary>
internal static class WorkTransitions
{
    internal static WorkItem Restart(WorkItem saved, ProviderIdentity identity, RunOptions run,
        WorkOptions limits, bool retry, bool replan)
    {
        WorkInvariants.Validate(saved);
        if (saved.State == WorkState.WaitingForInput)
        {
            throw new InvalidOperationException("Answer the pending question before continuing.");
        }
        if (saved.State is WorkState.Completed or WorkState.Cancelled
            || !replan && retry != (saved.State == WorkState.Failed))
        {
            throw new InvalidOperationException("Use retry for a failed task or resume for an unfinished task.");
        }
        if (saved.AccountId != identity.AccountId)
        {
            throw new InvalidOperationException("Restore the original task account.");
        }
        if (saved.State == WorkState.Failed && !saved.Steps.IsEmpty
            && saved.Results.Length >= saved.Steps.Length)
        {
            throw new InvalidOperationException("All steps are recorded. Review the results or start a new task.");
        }
        if (saved.RequiresTurnReview && !replan)
        {
            throw new InvalidOperationException("Review this legacy task and replan with current turn limits.");
        }
        var policy = WorkExecutionPolicy.Capture(run, saved.Policy);
        if (run.UseWorkflow && saved.Route is not null)
        {
            throw new InvalidOperationException("Adaptive plans cannot run on a host requiring workflow mode.");
        }
        saved = saved with
        {
            Limits = saved.Limits.Restrict(limits),
            Policy = policy,
            RequiresTurnReview = false,
            UseWorkflow = saved.UseWorkflow || run.UseWorkflow
        };
        if (saved.Validate && !WorkValidation.HasBudget(saved))
        {
            throw new InvalidOperationException("The saved task has no remaining budget.");
        }
        RequireFileAccess(saved.Files.Length, policy.Permissions);
        if (saved.ConnectorId is not null && policy.Permissions.ExternalMcp == ToolPermission.Deny)
        {
            throw new InvalidOperationException("External tools are disabled for this task.");
        }
        var state = replan || saved.ReviewPlan || saved.Steps.IsEmpty
            ? WorkState.Planning : WorkState.Running;
        return saved with
        {
            State = state,
            Attempt = Guid.NewGuid(),
            Approval = null,
            ReviewPlan = replan || saved.ReviewPlan,
            Error = null,
            Failure = null,
            Route = replan && saved.Route?.Strategy == WorkStrategy.Single ? null : saved.Route
        };
    }

    internal static void RequireFileAccess(int count, AgentPolicies permissions)
    {
        if (count > 0 && permissions.FileRead != ToolPermission.Allow)
        {
            throw new InvalidOperationException("Autonomous document tasks require permitted file reads.");
        }
    }

    internal static WorkItem Accept(WorkItem item, string answer, WorkEvidence evidence)
    {
        var results = item.Results.Add(answer);
        var state = results.Length == item.Steps.Length ? WorkState.Completed : WorkState.Running;
        return item with
        {
            Results = results,
            Evidence = item.Evidence.Add(evidence),
            State = state,
            PendingDraft = null,
            Error = null,
            Buffered = item.Buffered.RemoveAll(entry => entry.Evidence.Step == results.Length)
        };
    }

    internal static WorkItem Reject(WorkItem item, WorkDraft draft, WorkDecision decision)
    {
        var evidence = draft.Evidence;
        string reason = decision.Reason;
        draft = draft with { Reason = reason, Issue = WorkReadRepair.Describe(item, evidence, decision.Finding) };
        bool repair = decision.Action == WorkAction.Repair;
        bool replan = decision.Action == WorkAction.Replan;
        if (repair && WorkFallback.Sequential(item, evidence.Step) is { } ordered)
        {
            item = ordered;
        }
        return item with
        {
            PendingDraft = draft,
            Error = draft.Reason,
            Rejections = item.Rejections + 1,
            Buffered = replan ? [] : item.Buffered.RemoveAll(entry => entry.Evidence.Step == evidence.Step),
            Repairs = item.Repairs + (repair ? 1 : 0),
            State = repair ? WorkState.Running : replan ? WorkState.Planning : WorkState.NeedsReview
        };
    }

    internal static WorkItem Commit(WorkItem saved, WorkItem next, bool boundary, int? settlement, TimeSpan elapsed)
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
        var state = saved.State == WorkState.Pausing && next.Active
            ? boundary ? WorkState.Paused : WorkState.Pausing : next.State;
        return next with { State = state, Elapsed = elapsed };
    }
}
