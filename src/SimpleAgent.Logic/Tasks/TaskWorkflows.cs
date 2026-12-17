using System.Runtime.ExceptionServices;
using Microsoft.Agents.AI.Workflows;
using SimpleAgent.Hosting;

namespace SimpleAgent.Logic;

/// <summary>Orchestrates independent saved-task branches and routes validation results.</summary>
internal static class TaskWorkflows
{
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

    internal static async Task<WorkDecision> RouteAsync(Func<string> validate, Func<string, bool> canRetry,
        CancellationToken token)
    {
        Func<string, string> check = _ => validate();
        Func<string, WorkDecision> decide = reason => new(reason switch
        {
            ACCEPT => WorkAction.Accept,
            INPUT_MISMATCH => WorkAction.Review,
            _ when !canRetry(reason) => WorkAction.Review,
            CONFLICT => WorkAction.Replan,
            _ => WorkAction.Repair
        }, reason);
        var verify = check.BindAsExecutor(VALIDATE);
        var route = decide.BindAsExecutor(ROUTE);
        var graph = new WorkflowBuilder(verify).AddEdge(verify, route).WithOutputFrom(route).Build();
        await using var completed = await InProcessExecution.RunAsync(graph, START, cancellationToken: token);
        token.ThrowIfCancellationRequested();
        return completed.OutgoingEvents.OfType<WorkflowOutputEvent>().SingleOrDefault()?.Data as WorkDecision
            ?? throw new InvalidDataException("Task checks did not produce a decision.");
    }

    internal const string INPUT_MISMATCH = "Cite the exact calculation inputs or review the formula";
    internal const string CONFLICT = "Conflicting sources";
    internal const string ACCEPT = "accept";
    private const string PARALLEL = "parallel";
    private const string VALIDATE = "validate";
    private const string ROUTE = "route";
    private const string START = "start";
    private const string JOIN = "join";
    private const string FAILED = "failed";
}
