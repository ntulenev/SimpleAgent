using SimpleAgent.Models.Runs;
using System.Collections.Immutable;

namespace SimpleAgent.Hosting;

/// <summary>Checks persisted plan structure before recovery, scheduling or execution.</summary>
internal static class WorkInvariants
{
    internal static void Validate(WorkItem item)
    {
        if (!MemoryOptions.IsProfileName(item.Name) || string.IsNullOrWhiteSpace(item.Goal)
            || string.IsNullOrWhiteSpace(item.Provider) || string.IsNullOrWhiteSpace(item.Model)
            || item.Limits is not { IsValid: true } || item.Policy is { IsValid: false }
            || !Enum.IsDefined(item.State) || item.Requests < 0 || item.Tokens < 0 || item.Tools < 0
            || item.Elapsed < TimeSpan.Zero || item.KnowledgeCount < 0 || !Present(item.Files)
            || item.KnowledgeCount > item.Files.Length || item.Files.Any(file =>
                string.IsNullOrWhiteSpace(file.Path) || string.IsNullOrWhiteSpace(file.Digest))
            || !Present(item.Steps) || !Present(item.Results) || item.Results.Length > item.Steps.Length
            || !Present(item.Replies) || !Present(item.Notes) || !Present(item.Timeline)
            || !Present(item.Evidence) || item.Evidence.Any(entry => !Valid(entry))
            || !Present(item.Buffered) || item.Buffered.Any(draft => !Valid(draft))
            || item.PendingDraft is { } pending && !Valid(pending))
        {
            throw new InvalidDataException("Invalid saved task structure.");
        }

        ValidateUsage(item);
        ValidateBuffer(item);
        if (!item.Steps.IsEmpty)
        {
            WorkItem.ValidateSteps(item.Steps);
        }
        // Interrupted planning can leave a paused task without a plan. Old failed tasks with a
        // complete prefix remain readable for review, but cannot retry a nonexistent step.
        bool complete = !item.Steps.IsEmpty && item.Results.Length == item.Steps.Length;
        if (item.State == WorkState.Completed && !complete
            || complete && item.State is not (WorkState.Completed or WorkState.Failed or WorkState.Cancelled)
            || item.State == WorkState.WaitingForInput && string.IsNullOrWhiteSpace(item.Question))
        {
            throw new InvalidDataException("The saved task state does not match the plan.");
        }
    }

    private static void ValidateBuffer(WorkItem item)
    {
        if (item.Buffered.IsEmpty)
        {
            return;
        }
        int start = item.Results.Length;
        int end = start + 1;
        while (end < item.Steps.Length && WorkGraph.Concurrent(item.Steps[end]))
        {
            end++;
        }
        bool parallel = item.Parallel && start < item.Steps.Length &&
            (end > start + 1 || start > 0 && WorkGraph.Concurrent(item.Steps[start]));
        var seen = new HashSet<int>();
        foreach (var draft in item.Buffered)
        {
            int step = draft.Evidence.Step;
            if (item.ConnectorId is not null || !seen.Add(step) || step <= start || step >= item.Steps.Length
                || item.Evidence.Any(entry => entry.Step == step)
                || !(parallel && step <= end && HasReceipt(item, step) || Recovered(item, draft)))
            {
                throw new InvalidDataException("A saved result does not belong to the pending task group.");
            }
        }
    }

    private static bool HasReceipt(WorkItem item, int step) =>
        item.Timeline.Any(row => !row.Planning && row.Step == step && row.Duration.HasValue);

    private static bool Recovered(WorkItem item, WorkDraft draft)
    {
        // Adaptive fallback can reuse a finished branch or facts recovered from the direct read.
        int step = draft.Evidence.Step;
        return !item.Parallel && item.Validate && item.Route?.Strategy == WorkStrategy.CheckedSequential
            && step <= item.Files.Length && WorkDocuments.Binding(item, item.Steps[step - 1]) is not null
            && item.Route.FallbackFrom switch
            {
                WorkStrategy.CheckedParallel => HasReceipt(item, step),
                WorkStrategy.Single => draft.Evidence.RecoveredRows && !draft.Evidence.Facts.IsEmpty
                    && !draft.Evidence.Sources.IsEmpty && HasReceipt(item, 1),
                _ => false
            };
    }

    private static void ValidateUsage(WorkItem item)
    {
        if (item.Repairs < 0 || item.Replans < 0 || item.Rejections < 0)
        {
            throw new InvalidDataException("Negative task recovery count.");
        }
        // Older tasks can have charges from before the first recorded request.
        int prefix = item.Requests - item.Timeline.Length;
        long remaining = item.Tokens;
        int tools = item.Tools;
        for (int index = 0; index < item.Timeline.Length; index++)
        {
            var row = item.Timeline[index];
            if (prefix < 0 || row.Number != prefix + index + 1 || row.Step <= 0
                || row.Duration < TimeSpan.Zero || row.Tools < 0 || row.ToolErrors < 0 || row.ToolErrors > row.Tools
                || row.Input < 0 || row.Output < 0 || row.Total > remaining || row.Tools > tools
                || row.Total is >= 0 && !new TokenUsage(row.Input, row.Output, row.Total).CanCharge
                || row.Duration.HasValue && row.Total is (null or < 0) && !item.MissingUsage
                || !row.Duration.HasValue && (row.Total.HasValue || row.Input.HasValue || row.Output.HasValue))
            {
                throw new InvalidDataException("Invalid task request accounting.");
            }
            if (row.Total is >= 0)
            {
                remaining -= row.Total.Value;
            }
            tools -= row.Tools;
        }
        // Local calculations can cost tools outside model turns.
        if (prefix == 0 && remaining != 0)
        {
            throw new InvalidDataException("Task token count does not match request usage.");
        }
    }

    private static bool Valid(WorkDraft draft) => draft.Answer is not null && draft.Reason is not null
        && draft.Evidence is { } evidence && Valid(evidence);

    private static bool Valid(WorkEvidence evidence) => Present(evidence.Claims) && Present(evidence.Sources)
        && Present(evidence.Facts) && Present(evidence.Assumptions) && Present(evidence.Conflicts)
        && Present(evidence.Questions);

    private static bool Present<T>(ImmutableArray<T> values) where T : class =>
        !values.IsDefault && values.All(value => value is not null);
}
