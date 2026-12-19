using System.Collections.Immutable;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tasks;
using SimpleAgent.Models.Teams;

namespace SimpleAgent.Hosting;

/// <summary>Checks persisted plan structure before recovery, scheduling or execution.</summary>
internal static class WorkInvariants
{
    internal static void Validate(WorkItem item)
    {
        if (item.Corrections < 0 || item.Corrections > (item.Research?.MaxCorrections ?? 0)
            || item.Corrections > item.Rejections)
        {
            throw new InvalidDataException("Invalid research correction count.");
        }
        if (item.Review is { } review && (item.Research is null || string.IsNullOrWhiteSpace(review.Assessment)
            || review.Assessment.Length > ResearchReview.MAX_LENGTH
            || item.State == WorkState.Completed && !review.Ready))
        {
            throw new InvalidDataException("Invalid research review.");
        }
        if (item.Research is { } brief && (!item.Validate || item.Route is not null || item.ScheduledBy is not null
            || item.Limits is null || brief.Apply(item.Limits).MaxTokens != item.Limits.MaxTokens))
        {
            throw new InvalidDataException("Invalid research brief or limits.");
        }
        if (!MemoryOptions.IsProfileName(item.Name) || string.IsNullOrWhiteSpace(item.Goal)
            || string.IsNullOrWhiteSpace(item.Provider) || string.IsNullOrWhiteSpace(item.Model)
            || item.AccountId is not null && (string.IsNullOrWhiteSpace(item.AccountId)
                || item.Provider != ProviderIdentity.CODEX)
            || item.ScheduledBy is not null && !MemoryOptions.IsProfileName(item.ScheduledBy)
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

        try
        {
            WorkItem.ValidateResources(item.Goal, item.Files.Select(file => file.Path).ToArray());
        }
        catch (ArgumentException error)
        {
            throw new InvalidDataException("Invalid task goal or attachments.", error);
        }
        if (item.Route?.IsValidFor(item) == false || item.Results.Any(value => value.Length > WorkItem.MAX_RESULT)
            || item.Approval is { } approval && (!item.Active || approval.Id == Guid.Empty
                || item.Attempt == Guid.Empty || item.Attempt != approval.Attempt
                || string.IsNullOrWhiteSpace(approval.Tool) || string.IsNullOrWhiteSpace(approval.Arguments)
                || approval.Arguments.Length > WorkConsent.MAX_ARGUMENTS))
        {
            throw new InvalidDataException("Invalid saved strategy, result or approval.");
        }
        if (item.AgentRoutes.IsDefault || !item.AgentRoutes.IsEmpty
            && item.Research is not { Team: true, MaxUsd: null }
            || item.AgentRoutes.Any(route => route is null || !Enum.IsDefined(route.Role)
                || string.IsNullOrWhiteSpace(route.Model) || string.IsNullOrWhiteSpace(route.Provider))
            || item.AgentRoutes.DistinctBy(route => route.Role).Count() != item.AgentRoutes.Length)
        {
            throw new InvalidDataException("Invalid saved specialist routes.");
        }
        ValidateEvidence(item);
        ValidateUsage(item);
        if (!item.Steps.IsEmpty)
        {
            WorkItem.ValidateSteps(item.Steps);
            WorkGraph.Validate(item, item.Steps);
        }
        ValidateBuffer(item);
        ValidateJudgments(item);
        if (item.Replies.Any(reply => reply.Step <= 0 || reply.Step > item.Steps.Length
            || reply.Step > item.Results.Length + 1 || string.IsNullOrWhiteSpace(reply.Question)
            || string.IsNullOrWhiteSpace(reply.Answer) || reply.Answer.Length > WorkItem.MAX_GOAL_LENGTH))
        {
            throw new InvalidDataException("Invalid task reply.");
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

    private static void ValidateJudgments(WorkItem item)
    {
        if (item.Review is null && item.Critique is null && item.PendingDraft?.Critique is null)
        {
            return;
        }
        int count = ResearchRequirement.From(item).Length;
        int claims = item.Evidence.Where(entry => entry.Step < item.Steps.Length).Sum(entry => entry.Claims.Length);
        // Earlier checkpoints only had a summary or claim checks. Reassess them before synthesis.
        if (item.Review is { } review && (review.Coverage.IsDefault || review.Claims.IsDefault
                || review.Disputes.IsDefault || !review.Coverage.IsEmpty && !review.ValidFor(claims, count))
            || item.Critique is { } final && (item.Research is null || item.State != WorkState.Completed
                || !final.Ready || item.Evidence.LastOrDefault() is not { } last || last.Step != item.Steps.Length
                || !final.ValidFor(last.Claims.Length, count))
            || item.PendingDraft?.Critique is { } rejected && (item.Research is null || rejected.Ready
                || item.PendingDraft.Evidence.Step != item.Steps.Length
                || !rejected.ValidFor(item.PendingDraft.Evidence.Claims.Length, count)))
        {
            throw new InvalidDataException("Research judgments do not match the reviewed material.");
        }
    }

    private static void ValidateEvidence(WorkItem item)
    {
        var sources = new Dictionary<SourceId, WorkSource>();
        var facts = new HashSet<FactId>();
        int previous = 0;
        // Older tasks may have a completed prefix with no structured findings.
        foreach (var entry in item.Evidence)
        {
            if (entry.Step <= previous || entry.Step > item.Results.Length)
            {
                throw new InvalidDataException("Invalid completed evidence step.");
            }
            CheckReferences(entry, sources, facts);
            if (entry.ExecutedFormula is not null)
            {
                VerifyCalculation(item, entry);
            }
            previous = entry.Step;
        }
        if (item.Policy is not null && item.Validate)
        {
            for (int index = 0; index < item.Results.Length; index++)
            {
                if (WorkFormula.Parse(item, item.Steps, index) is not null
                    && !item.Evidence.Any(step => step.Step == index + 1 && step.ExecutedFormula is not null))
                {
                    throw new InvalidDataException("A completed calculation requires its executed formula.");
                }
            }
        }
        if (item.PendingDraft is { } pending)
        {
            if (pending.Evidence.Step != item.Results.Length + 1 || pending.Evidence.Step > item.Steps.Length)
            {
                throw new InvalidDataException("Invalid pending draft step.");
            }
            CheckReferences(pending.Evidence, new(sources), [.. facts]);
        }
        foreach (var draft in item.Buffered)
        {
            // Independent drafts cannot cite unpublished siblings.
            CheckReferences(draft.Evidence, new(sources), [.. facts]);
        }
    }

    private static void VerifyCalculation(WorkItem item, WorkEvidence entry)
    {
        int index = entry.Step - 1;
        var prefix = item with
        {
            Evidence = [.. item.Evidence.TakeWhile(step => step.Step < entry.Step)],
            Results = item.Results[..index]
        };
        // Manual edits affect only future bindings. Earlier steps may have run with either operand policy.
        var planned = WorkFormula.Parse(prefix, item.Steps, index);
        if (planned is null || entry.ExecutedFormula is not { } actual
            || actual != planned && actual != planned.Bind(prefix with { FixedOperands = false })
            || actual.Evaluate(prefix) is not { } replay
            || replay.Answer != item.Results[index] || !entry.Facts.SequenceEqual(replay.Evidence.Facts)
            || !entry.Claims.SequenceEqual(replay.Evidence.Claims)
            || entry.Sources is not [var source] || source.Tool != replay.Evidence.Sources[0].Tool
            || source.Excerpt != replay.Answer || source.Detail != replay.Evidence.Sources[0].Detail
            || source.Origin != replay.Evidence.Sources[0].Origin)
        {
            throw new InvalidDataException("Saved calculation does not match its plan and inputs.");
        }
    }

    private static void CheckReferences(WorkEvidence entry, Dictionary<SourceId, WorkSource> sources,
        HashSet<FactId> facts)
    {
        int ordinal = 0;
        foreach (var source in entry.Sources)
        {
            if (source.Key != SourceId.Create(entry.Step, ++ordinal) || !sources.TryAdd(source.Key, source)
                || source.Excerpt is null || source.Tool is null || source.Origin is null || source.Detail is null
                || !Present(source.Cells) || source.Documents is { } names && !Present(names)
                || source.Tool == SimpleAgent.Models.Tools.ToolNames.TABLE_READ && !source.Cells.IsEmpty
                    && !source.Cells.SequenceEqual(WorkTableCells.Read(source.Excerpt, source.Truncated)))
            {
                throw new InvalidDataException("Invalid evidence source.");
            }
        }
        ordinal = 0;
        if (entry.ExecutedFormula is { } formula && (!Enum.IsDefined(formula.Operation)
            || !facts.Contains(formula.Left) || !facts.Contains(formula.Right))
            || entry.Operand is { } operand && (string.IsNullOrWhiteSpace(operand.Key)
                || !entry.Facts.Any(f => f.Key == operand.Reference)))
        {
            throw new InvalidDataException("Invalid calculation references.");
        }
        foreach (var fact in entry.Facts)
        {
            if (fact.Key != FactId.Create(entry.Step, ++ordinal) || !facts.Add(fact.Key)
                || !entry.Sources.Any(source => source.Key == fact.SourceKey && source.SupportsQuote(fact.Quote)))
            {
                throw new InvalidDataException("Invalid evidence fact.");
            }
        }
        if (entry.Claims.Any(claim => claim.Claim is null || claim.Quote is null
            || claim.SourceKey is { } key && (!sources.TryGetValue(key, out var source)
                || !source.SupportsQuote(claim.Quote))))
        {
            throw new InvalidDataException("Invalid evidence claim.");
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
        if (item.Revision < 0 || item.Repairs < 0 || item.Replans < 0 || item.Rejections < 0)
        {
            throw new InvalidDataException("Negative task recovery count.");
        }
        // Older tasks can have charges from before the first recorded request.
        int prefix = item.Requests - item.Timeline.Length;
        if (prefix < 0 || item.PriorRequests < 0 || item.PriorTokens < 0
            || (item.SchemaVersion != 0 || item.Policy is not null) && prefix != item.PriorRequests)
        {
            throw new InvalidDataException("Task history does not match the saved request count.");
        }
        long remaining = item.Tokens;
        int tools = item.Tools;
        for (int index = 0; index < item.Timeline.Length; index++)
        {
            var row = item.Timeline[index];
            // Replanning can shorten the current plan. Earlier request numbers keep their original step.
            if (row.Role.HasValue != (item.Research?.Team == true)
                || row.Role is { } role && (!Enum.IsDefined(role) || role == AgentRole.Supervisor)
                || row.ToolNames.IsDefault || row.ToolNames.Length > row.Tools
                || row.ToolNames.Any(string.IsNullOrWhiteSpace)
                || row.Total < 0 || row.Number != prefix + index + 1 || row.Step is <= 0 or > WorkItem.MAX_STEPS
                || row.EstimatedUsd is { } cost && (cost < 0
                    || cost != item.Limits.Estimate(row.Input, row.Output, row.Total))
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
        if (prefix == 0 && remaining != 0
            || (item.SchemaVersion != 0 || item.Policy is not null) && remaining != item.PriorTokens)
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
