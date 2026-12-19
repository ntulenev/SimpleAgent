using SimpleAgent.Logic;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Teams;

namespace SimpleAgent.Hosting;

/// <summary>Coordinates parallel gathering, local calculations, evidence checks and step acceptance.</summary>
internal sealed class WorkPipeline : IWorkPipeline
{
    /// <summary>Connects step execution and the planner used for validation retries.</summary>
    /// <param name="steps">Isolated worker for individual steps.</param>
    /// <param name="planning">Creates an isolated client for each planning request.</param>
    public WorkPipeline(IWorkStepRunner steps, IPlanningClientFactory planning)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(planning);
        _planning = planning;
        _steps = steps;
    }

    /// <inheritdoc/>
    public async Task<WorkItem> RunAsync(WorkExecution work, IReadOnlyList<Attachment> files, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(files);
        while (work.Item.Active)
        {
            token.ThrowIfCancellationRequested();
            if (ResearchFollowUp.Next(work.Item) is { } expanded)
            {
                work.Save(expanded, boundary: true);
                continue;
            }
            if (work.Item.Research is not null && work.Item.Review?.Covers(work.Item) != true
                && work.Item.Results.Length == work.Item.Steps.Length - 1)
            {
                if (!WorkValidation.HasBudget(work.Item) || work.Item.Budget.Requests < REVIEW_AND_REPORT)
                {
                    return work.Save(work.Item with
                    {
                        State = WorkState.NeedsReview,
                        Error = "Insufficient budget for review, synthesis and critique."
                    });
                }
                using var reviewer = _planning.Create(
                    work.Item.Research?.Team == true ? AgentRole.Verifier : null);
                var review = await WorkTelemetry.MeasureAsync("review",
                    () => ResearchReview.AssessAsync(reviewer, work, token));
                work.Save(work.Item with
                {
                    Review = review,
                    State = review.Ready ? WorkState.Running : WorkState.NeedsReview,
                    Error = review.Ready ? null : review.Explanation
                }, boundary: true);
                continue;
            }
            var local = work.Item.Research is null ? WorkFinalizer.Render(work.Item) : null;
            if (work.Item.Validate && !WorkValidation.HasBudget(work.Item)
                && (local is null || work.Item.MissingUsage || work.Item.Budget.Tokens < 0)
                && !work.Item.Buffered.Any(draft => draft.Evidence.Step == work.Item.Results.Length + 1))
            {
                work.Save(work.Item with { State = WorkState.NeedsReview, Error = "Budget exhausted" });
                break;
            }
            try
            {
                await WorkGraph.GatherAsync(work, (child, ct) => _steps.RunAsync(child, files, ct), token);
            }
            catch (InvalidDataException error) when (!token.IsCancellationRequested
                && error.Data[typeof(WorkFailure)] is int step
                && WorkFallback.Sequential(work.Item, step) is { } ordered)
            {
                work.Save(ordered, boundary: true);
                continue;
            }
            var buffered = work.Item.Buffered.FirstOrDefault(entry =>
                entry.Evidence.Step == work.Item.Results.Length + 1);
            var current = work.Item;
            if (buffered is null && WorkFormula.Parse(current, current.Steps,
                current.Results.Length) is { } formula)
            {
                formula = formula.Bind(current);
                if (!formula.MatchesMeasures(current))
                {
                    return work.Save(current with
                    {
                        State = WorkState.NeedsReview,
                        Error = "Check the selected fact against the subject and measure named in the goal."
                    });
                }
                if (WorkRecord.MissingOperand(current, formula))
                {
                    // Only the final synthesis remains. Keep both reads and do not invent a numeric fact.
                    work.Save(current with { Steps = current.Steps.RemoveAt(current.Results.Length) },
                        boundary: true);
                    continue;
                }
                if (current.Research?.Team == true && TeamBudget.Remaining(current, current.Results.Length + 1,
                    AgentRole.DataAnalyst).Tools == 0)
                {
                    throw new AgentBudgetException();
                }
                if (current.Budget.Tools > 0)
                {
                    work.Save(current with { Tools = current.Tools + 1 });
                    buffered = formula.Evaluate(current);
                }
                if (buffered is null)
                {
                    work.Save(work.Item with
                    {
                        State = WorkState.NeedsReview,
                        Error = "Check calculation inputs, decimal range and tool budget."
                    });
                    break;
                }
            }
            buffered ??= local;
            (string Answer, WorkEvidence Evidence) result;
            try
            {
                result = buffered is null
                    ? await WorkTelemetry.MeasureAsync("step", () => _steps.RunAsync(work, files, token))
                    : (buffered.Answer, buffered.Evidence);
            }
            catch (InvalidDataException error) when (!token.IsCancellationRequested
                && error.Data[typeof(EvidenceRejection)] is EvidenceRejection
                && WorkFallback.Checked(work.Item, work.Reads) is { } fallback)
            {
                work.Save(fallback, boundary: true);
                continue;
            }
            if (result.Evidence.Malformed)
            {
                return work.Save(work.Item with
                {
                    State = WorkState.NeedsReview,
                    Buffered = [],
                    Error = "Invalid step response. Review the plan before resuming."
                });
            }
            if (!result.Evidence.Questions.IsEmpty && !CanRetryLookup(work.Item, result.Evidence))
            {
                work.Save(work.Item with
                {
                    State = WorkState.WaitingForInput,
                    Buffered = [],
                    PendingDraft = new WorkDraft(result.Answer, result.Evidence, "Answer required"),
                    Error = null
                });
                break;
            }
            if (!result.Evidence.Facts.IsEmpty && WorkOperand.Select(work.Item, result.Evidence) is { } operand)
            {
                result.Evidence = result.Evidence with { Operand = operand };
            }
            if (work.Item.Validate && !await AcceptAsync(work, result.Answer, result.Evidence, token))
            {
                continue;
            }
            var accepted = work.Item;
            if (accepted.Research is not null && result.Evidence.Step == accepted.Steps.Length)
            {
                var draft = new WorkDraft(result.Answer, result.Evidence, string.Empty);
                if (!WorkValidation.HasBudget(accepted) || accepted.State != WorkState.Running)
                {
                    work.Save(accepted with
                    {
                        State = accepted.State == WorkState.Pausing ? WorkState.Paused : WorkState.NeedsReview,
                        Error = "Final critique required before publication.",
                        PendingDraft = draft with { Reason = "Awaiting final critique" }
                    }, boundary: true);
                    continue;
                }
                if (ResearchCorrection.Repeated(accepted, draft))
                {
                    work.Save(accepted with { State = WorkState.NeedsReview, Error = ResearchCorrection.NO_PROGRESS });
                    continue;
                }
                using var critic = _planning.Create(
                    work.Item.Research?.Team == true ? AgentRole.Critic : null);
                var verdict = await WorkTelemetry.MeasureAsync("critique",
                    () => ResearchReview.AssessAsync(critic, work, token, draft));
                if (!verdict.Ready)
                {
                    work.Save(ResearchCorrection.Reject(work.Item, draft, verdict), boundary: true);
                    continue;
                }
                accepted = work.Item with { Critique = verdict };
            }
            work.Save(WorkTransitions.Accept(accepted, result.Answer, result.Evidence), boundary: true);
        }
        return work.Item;
    }

    private static bool CanRetryLookup(WorkItem item, WorkEvidence evidence) =>
        TaskWorkflows.CanRetryLookup(item, item.PendingDraft is not null, evidence.NeedsLookup,
            !evidence.Conflicts.IsEmpty, evidence.Step, item.Budget)
        && WorkDocuments.Binding(item, item.Steps[evidence.Step - 1]) is not null
        && WorkValidation.HasBudget(item);

    private async Task<bool> AcceptAsync(WorkExecution work, string answer, WorkEvidence evidence,
        CancellationToken token)
    {
        var item = work.Item;
        var draft = new WorkDraft(answer, evidence, string.Empty);
        var decision = await WorkValidation.RouteAsync(item, draft, token);
        if (decision.Action == WorkAction.Accept)
        {
            return true;
        }
        if (item.Research is not null && decision.Action == WorkAction.Replan && !ResearchFollowUp.CanExpand(item))
        {
            decision = decision with { Action = WorkAction.Review };
        }
        work.Save(WorkTransitions.Reject(item, draft, decision), boundary: true);
        if (decision.Action == WorkAction.Replan && work.Item.Active)
        {
            using var planner = _planning.Create(
                work.Item.Research?.Team == true ? AgentRole.Planner : null);
            var revised = await WorkTelemetry.MeasureAsync("replan",
                () => WorkPlanner.PlanAsync(planner, work, token));
            work.Save(work.Item with
            {
                Steps = revised,
                Review = null,
                Error = item.Research is not null && revised.SequenceEqual(item.Steps, StringComparer.OrdinalIgnoreCase)
                    ? "The proposed plan repeated the same steps. Review the unresolved conflict."
                    : work.Item.Error,
                State = WorkState.NeedsReview,
                Replans = item.Replans + 1
            });
        }
        return false;
    }

    private const int REVIEW_AND_REPORT = 3;
    private readonly IWorkStepRunner _steps;
    private readonly IPlanningClientFactory _planning;
}
