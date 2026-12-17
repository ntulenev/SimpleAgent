using System.Runtime.ExceptionServices;
using Microsoft.Agents.AI.Workflows;
using SimpleAgent.Hosting;

namespace SimpleAgent.Logic;

/// <summary>Orchestrates independent saved-task branches and routes validation results.</summary>
internal static class TaskWorkflows
{
    internal static bool Concurrent(string step) => step.StartsWith(PREFIX, StringComparison.Ordinal);

    internal static Task GatherStepsAsync(WorkSnapshot item, WorkBudget budget, int maxParallelism,
        bool pending, Func<int, int, CancellationToken, Task> branch, CancellationToken token)
    {
        int start = item.Results.Length;
        int width = Math.Min(maxParallelism, budget.Requests);
        if (!item.Parallel || item.ConnectorId is not null || width < MIN_BRANCHES || pending
            || start + 1 >= item.Steps.Length || !Concurrent(item.Steps[start + 1]))
        {
            return Task.CompletedTask;
        }
        int count = 1 + item.Steps.Skip(start + 1).Take(width - 1).TakeWhile(Concurrent).Count();
        return GatherAsync(count, (index, cancellation) =>
        {
            int share = budget.Tools / count + (index < budget.Tools % count ? 1 : 0);
            return branch(start + index + 1, share, cancellation);
        }, token);
    }

    internal static bool CanRetryLookup(WorkSnapshot item, bool pending, bool lookup, bool conflicts,
        int step, WorkBudget budget) =>
        item is { Validate: true, ConnectorId: null, Web: false, State: WorkState.Running }
        && !pending && lookup && !conflicts && step < item.Steps.Length && budget.Tools > 0;

    internal static async Task GatherAsync(int count, Func<int, CancellationToken, Task> branch,
        CancellationToken token)
    {
        ExceptionDispatchInfo? failure = null;
        Func<string, CancellationToken, ValueTask<string>> collect = async (_, cancellation) =>
        {
            try
            {
                await Task.WhenAll(Enumerable.Range(0, count).Select(i => branch(i, cancellation)));
                return JOIN;
            }
            catch (Exception error)
            {
                failure = ExceptionDispatchInfo.Capture(error);
                return FAILED;
            }
        };
        Func<string, string> barrier = result => result;
        var fork = collect.BindAsExecutor(PARALLEL);
        var join = barrier.BindAsExecutor(JOIN);
        var graph = new WorkflowBuilder(fork).AddEdge(fork, join).WithOutputFrom(join).Build();
        await using var completed = await InProcessExecution.RunAsync(graph, START, cancellationToken: token);
        token.ThrowIfCancellationRequested();
        failure?.Throw();
        if (completed.OutgoingEvents.OfType<WorkflowOutputEvent>().SingleOrDefault()?.Data as string != JOIN)
        {
            throw new InvalidDataException("Parallel execution did not reach the join.");
        }
    }

    internal static async Task<WorkDecision> RouteAsync(
        Func<WorkFinding> validate, Func<WorkFinding, bool> canRetry,
        CancellationToken token)
    {
        Func<string, WorkFinding> check = _ => validate();
        Func<WorkFinding, WorkDecision> decide = finding => new(finding.Kind switch
        {
            WorkFindingKind.Accept => WorkAction.Accept,
            WorkFindingKind.InputMismatch => WorkAction.Review,
            _ when !canRetry(finding) => WorkAction.Review,
            WorkFindingKind.Conflict => WorkAction.Replan,
            _ => WorkAction.Repair
        }, finding);
        var verify = check.BindAsExecutor(VALIDATE);
        var route = decide.BindAsExecutor(ROUTE);
        var graph = new WorkflowBuilder(verify).AddEdge(verify, route).WithOutputFrom(route).Build();
        await using var completed = await InProcessExecution.RunAsync(graph, START, cancellationToken: token);
        token.ThrowIfCancellationRequested();
        return completed.OutgoingEvents.OfType<WorkflowOutputEvent>().SingleOrDefault()?.Data as WorkDecision
            ?? throw new InvalidDataException("Task checks did not produce a decision.");
    }

    private const int MIN_BRANCHES = 2;
    internal const string PREFIX = "+ ";
    private const string PARALLEL = "parallel";
    private const string VALIDATE = "validate";
    private const string ROUTE = "route";
    private const string START = "start";
    private const string JOIN = "join";
    private const string FAILED = "failed";
}
