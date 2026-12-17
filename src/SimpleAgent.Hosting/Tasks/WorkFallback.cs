using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>Changes an adaptive local task to ordered checks once, keeping the same budget and checkpoint.</summary>
internal static class WorkFallback
{
    internal static WorkItem? Sequential(WorkItem item, int failedStep)
    {
        if (!Allowed(item) || !item.Parallel || item.Route?.Strategy != WorkStrategy.CheckedParallel
            || failedStep <= item.Results.Length || failedStep >= item.Steps.Length
            || WorkDocuments.Binding(item, item.Steps[failedStep - 1]) is null
            || !(WorkGraph.Concurrent(item.Steps[failedStep - 1]) || WorkGraph.Concurrent(item.Steps[failedStep])))
        {
            return null;
        }
        return item with
        {
            Route = Changed(WorkStrategy.CheckedParallel, "Retry an independent read in order after a branch failed."),
            Parallel = false,
            Steps = [.. item.Steps.Select((step, index) => index >= item.Results.Length && WorkGraph.Concurrent(step)
                ? step[WorkGraph.PREFIX.Length..] : step)],
            Buffered = item.Buffered.RemoveAll(draft => draft.Evidence.Step == failedStep)
        };
    }

    internal static WorkItem? Checked(WorkItem item, IEnumerable<ToolExecution> observations)
    {
        if (!Allowed(item) || item.Route?.Strategy != WorkStrategy.Single || !item.Results.IsEmpty
            || item.Steps is not [WorkRoute.DIRECT_STEP] || !WorkFinalizer.Requested(item.Goal)
            || WorkConstraints.ReadQuestion(item.Goal) is not
                ({ Result: WorkResultKind.Equality or WorkResultKind.Name } or { AllowAmbiguous: true }
                    or { AllowUnknown: true }))
        {
            return null;
        }
        string[] names = [.. WorkDocuments.Names(item).OrderBy(name => DocumentRecords.Position(item.Goal, name))];
        if (names.Any(name => DocumentRecords.Position(item.Goal, name) < 0 || !WorkRoute.Supported(name)))
        {
            return null;
        }
        var candidate = item with
        {
            Route = Changed(WorkStrategy.Single, "Check each document after the direct evidence check failed."),
            Steps = [.. names.Select(name => $"[file:{name}] Extract the requested records for the original goal."),
                "Report the requested result with the exact records."],
            Validate = true,
            Rejections = item.Rejections + 1
        };
        for (int index = 0; index < names.Length; index++)
        {
            var reads = observations.Where(run => run.DocumentName == names[index]);
            int step = index + 1;
            var evidence = new WorkEvidence
            {
                Step = step,
                Sources = WorkEvidence.ObserveSources(candidate, reads, [], step)
            };
            if (WorkReadRepair.Recover(candidate, evidence) is not { } facts)
            {
                continue;
            }
            var draft = new WorkDraft(string.Join(Environment.NewLine, facts.Select(fact => fact.Quote)), evidence with
            {
                Structured = true,
                Fulfilled = true,
                RecoveredRows = true,
                Facts = facts,
                Claims = [.. facts.Select(fact => WorkClaim.Resolve(fact.Quote, fact.Quote, fact.SourceKey))]
            }, string.Empty);
            candidate = candidate with { Buffered = candidate.Buffered.Add(draft) };
        }
        int missing = names.Length - candidate.Buffered.Length;
        return item.Budget.Tools >= missing
            && item.Budget.Requests >= missing * READ_TURNS + REPORT ? candidate : null;
    }

    private static WorkRoute Changed(WorkStrategy previous, string reason) =>
        new(WorkStrategy.CheckedSequential, reason) { FallbackFrom = previous };

    private static bool Allowed(WorkItem item) =>
        item is
        {
            State: WorkState.Running, Route.FallbackFrom: null, Web: false, ConnectorId: null,
            UseWorkflow: false, Skill: null, KnowledgeCount: 0, Files.Length: PAIR, PendingDraft: null
        }
        && item.Notes.IsEmpty && item.Replies.IsEmpty && item.Budget.Tools > 0
        && item.Timeline.All(request => request.Total is >= 0) && WorkValidation.HasBudget(item);

    private const int PAIR = 2;
    private const int READ_TURNS = 2;
    private const int REPORT = 1;
}
