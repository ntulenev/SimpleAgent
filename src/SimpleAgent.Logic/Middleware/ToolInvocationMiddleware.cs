using Microsoft.Extensions.AI;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Logic;

/// <summary>Validates framework call identities and reports successful or rejected tool executions.</summary>
internal sealed class ToolInvocationMiddleware
{
    internal ToolInvocationMiddleware(RunContext run)
    {
        ArgumentNullException.ThrowIfNull(run);
        _run = run;
    }

    internal async ValueTask<object?> InvokeAsync(FunctionInvocationContext context, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(context);
        token.ThrowIfCancellationRequested();
        var call = RunFunction.Original(context.Arguments);
        if (context.CallContent.CallId != call.Id.Value || context.CallContent.Name != context.Function.Name)
        {
            throw new InvalidDataException("Mismatched invocation identity.");
        }

        _run.Start(call);
        var result = await context.Function.InvokeAsync(context.Arguments, token);
        if (result is not FunctionResultContent { RawRepresentation: ToolExecution execution } content
            || content.CallId != call.Id.Value || execution.Call != call)
        {
            throw new InvalidDataException("Mismatched tool result.");
        }

        _run.Finish(execution);
        return result;
    }

    private readonly RunContext _run;
}
