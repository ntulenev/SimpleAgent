namespace SimpleAgent.Hosting;

/// <summary>Extends a reviewed plan only with bounded checks on existing questions and observations.</summary>
internal static class ResearchFollowUp
{
    internal static WorkItem? Next(WorkItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!CanExpand(item) || item.Results.Length != item.Steps.Length - 1
            || item.PendingDraft is not null || !item.Buffered.IsEmpty || item.Steps.Length >= WorkItem.MAX_STEPS
            || item.Coverage is not { } coverage)
        {
            return null;
        }
        // Never investigate a follow-up recursively. A persistent issue goes to independent review.
        var candidates = coverage.Gaps.Where(number => !item.Steps[number - 1].StartsWith(PREFIX,
            StringComparison.Ordinal)).Select(number => FormattableString.Invariant(
                $"{PREFIX} question {number} using approved sources. Cite evidence or explain the gap."));
        if (!coverage.Discrepancies.IsEmpty)
        {
            candidates = candidates.Append(RECONCILE);
        }
        string? check = candidates.FirstOrDefault(step => !item.Steps.Contains(step, StringComparer.OrdinalIgnoreCase));
        if (check is null)
        {
            return null;
        }
        var steps = item.Steps.Insert(item.Results.Length, check);
        WorkGraph.Validate(item, steps);
        WorkConstraints.Validate(item, steps);
        return item with { Steps = steps, Review = null, Replans = item.Replans + 1 };
    }

    internal static bool CanExpand(WorkItem item) => item.Research is { } brief
        && item.State == WorkState.Running && item.Replans < brief.MaxReplans
        && item.Budget.Requests >= MIN_REQUESTS && WorkValidation.HasBudget(item);

    private const int MIN_REQUESTS = 3; // Follow-up, independent review and report.
    private const string PREFIX = "Cross-check";
    private const string RECONCILE = PREFIX +
        " the flagged values against existing sources. Cite the differences, their scope and any uncertainty.";
}
