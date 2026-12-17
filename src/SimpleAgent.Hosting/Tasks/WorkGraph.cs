using System.Collections.Immutable;
using System.Runtime.ExceptionServices;
using Microsoft.Agents.AI.Workflows;

namespace SimpleAgent.Hosting;

/// <summary>Executes bounded independent branches before the next ordered dependency barrier.</summary>
internal static class WorkGraph
{
    internal static bool Concurrent(string step) => step.StartsWith(PREFIX, StringComparison.Ordinal);

    internal static void Validate(WorkItem item, ImmutableArray<string> steps)
    {
        for (int index = item.Results.Length; index < steps.Length; index++)
        {
            try
            {
                WorkDocuments.Binding(item, steps[index]);
            }
            catch (InvalidDataException error)
            {
                throw WorkPlanIssue.Invalid(WorkPlanIssueCodes.FILE_BINDING, error.Message, index + 1);
            }
            WorkFormula.Parse(item, steps, index);
        }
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
        int start = item.Results.Length;
        int width = Math.Min(item.Limits.MaxParallelism, item.Budget.Requests);
        if (!item.Parallel || item.ConnectorId is not null || width < MIN_BRANCHES || item.PendingDraft is not null
            || !item.Buffered.IsEmpty || start + 1 >= item.Steps.Length || !Concurrent(item.Steps[start + 1]))
        {
            return;
        }
        int count = 1 + item.Steps.Skip(start + 1).Take(width - 1).TakeWhile(Concurrent).Count();
        int remaining = item.Budget.Tools;
        ExceptionDispatchInfo? failure = null;
        async Task BranchAsync(int index, CancellationToken cancellation)
        {
            int share = remaining / count + (index < remaining % count ? 1 : 0);
            var child = new WorkExecution(work, start + index + 1, share);
            try
            {
                var result = await WorkTelemetry.MeasureAsync("step", () => run(child, cancellation));
                child.Buffer(new WorkDraft(result.Answer, result.Evidence, string.Empty));
            }
            catch (Exception error)
            {
                error.Data[typeof(WorkFailure)] = start + index + 1;
                throw;
            }
        }

        Func<string, CancellationToken, ValueTask<string>> collect = async (_, cancellation) =>
        {
            try
            {
                await Task.WhenAll(Enumerable.Range(0, count).Select(i => BranchAsync(i, cancellation)));
                return JOIN;
            }
            catch (Exception error)
            {
                failure = ExceptionDispatchInfo.Capture(error);
                return FAILED;
            }
        };
        Func<string, string> barrier = result => result;
        var fork = collect.BindAsExecutor("parallel");
        var join = barrier.BindAsExecutor(JOIN);
        var graph = new WorkflowBuilder(fork).AddEdge(fork, join).WithOutputFrom(join).Build();
        await using var completed = await InProcessExecution.RunAsync(graph, "start", cancellationToken: token);
        token.ThrowIfCancellationRequested();
        failure?.Throw();
        if (completed.OutgoingEvents.OfType<WorkflowOutputEvent>().SingleOrDefault()?.Data as string != JOIN)
        {
            throw new InvalidDataException("Parallel execution did not reach the join.");
        }
    }

    private const int MIN_BRANCHES = 2;
    internal const string PREFIX = "+ ";
    private const string JOIN = "join";
    private const string FAILED = "failed";
}
