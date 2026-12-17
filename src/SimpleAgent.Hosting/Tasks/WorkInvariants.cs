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
