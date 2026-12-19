using System.Collections.Immutable;
using SimpleAgent.Logic;

namespace SimpleAgent.Hosting;

/// <summary>Executes bounded independent branches before the next ordered dependency barrier.</summary>
internal static class WorkGraph
{
    internal static bool Concurrent(string step) => TaskWorkflows.Concurrent(step);

    internal static void Validate(WorkItem item, ImmutableArray<string> steps)
    {
        ResearchQuestion.Validate(item, steps);
        for (int index = 0; index < steps.Length; index++)
        {
            try
            {
                WorkDocuments.Binding(item, steps[index]);
            }
            catch (InvalidDataException error)
            {
                throw WorkPlanIssue.Invalid(WorkPlanIssueCodes.FILE_BINDING, error.Message, index + 1);
            }
            if (index >= item.Results.Length)
            {
                WorkFormula.Parse(item, steps, index);
            }
        }
        TeamSupervisor.Validate(item, steps);
        if (item.Parallel && (Concurrent(steps[0]) || Concurrent(steps[^1])
            || steps.Any(step => Concurrent(step) && string.IsNullOrWhiteSpace(step[PREFIX.Length..]))))
        {
            throw WorkPlanIssue.Invalid(
                WorkPlanIssueCodes.PARALLEL_GROUP, "A parallel plan needs an unmarked first and final step.");
        }
    }

    internal static async Task GatherAsync(WorkExecution work,
        Func<WorkExecution, CancellationToken, Task<(string Answer, WorkEvidence Evidence)>> run,
        CancellationToken token)
    {
        var item = work.Item;
        async Task BranchAsync(int number, int share, CancellationToken cancellation)
        {
            var child = new WorkExecution(work, number, share);
            try
            {
                var result = await WorkTelemetry.MeasureAsync("step", () => run(child, cancellation));
                child.Buffer(new WorkDraft(result.Answer, result.Evidence, string.Empty));
            }
            catch (Exception error)
            {
                error.Data[typeof(WorkFailure)] = number;
                throw;
            }
        }

        int width = item.Limits.MaxParallelism;
        if (item.Research is not null)
        {
            if (item.Research.MaxWorkers is { } maximum)
            {
                width = Math.Min(width, maximum);
            }
            // Reserve review, report and critique calls when sizing a parallel batch.
            const int reportRequests = 3;
            width = Math.Min(width, Math.Max(1, item.Budget.Requests - reportRequests));
        }
        await TaskWorkflows.GatherStepsAsync(item, item.Budget, width,
            item.PendingDraft is not null || !item.Buffered.IsEmpty, BranchAsync, token);
    }

    internal const string PREFIX = TaskWorkflows.PREFIX;
}
