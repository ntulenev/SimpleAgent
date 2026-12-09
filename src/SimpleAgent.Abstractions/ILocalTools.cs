using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Abstractions;

/// <summary>Executes a requested local function against the selected document and calculator.</summary>
public interface ILocalTools
{
    /// <summary>Creates task-local interactive page state on web-enabled hosts.</summary>
    IInteractiveWebSession? StartWebSession() => null;

    /// <summary>Returns the completed call or a recoverable tool error.</summary>
    /// <param name="call">The requested function and its arguments.</param>
    /// <param name="attachment">The document available to this task.</param>
    ToolExecution Execute(FunctionCall call, Attachment? attachment);

    /// <summary>Dispatches a cancellable function under the current task's attachment allowance.</summary>
    /// <param name="call">The requested function.</param>
    /// <param name="attachment">The selected attachment.</param>
    /// <param name="allowance">The limits shared by all calls in this task.</param>
    /// <param name="token">Cancels the tool operation.</param>
    Task<ToolExecution> ExecuteAsync(FunctionCall call, Attachment? attachment, AttachmentAllowance allowance,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(Execute(call, attachment));
    }

    /// <summary>Dispatches a cancellable function with the current task’s browser state.</summary>
    /// <param name="call">The requested function.</param>
    /// <param name="attachment">The selected attachment.</param>
    /// <param name="allowance">The limits shared by all calls in this task.</param>
    /// <param name="token">Cancels the tool operation.</param>
    /// <param name="session">The interactive pages owned by this run.</param>
    Task<ToolExecution> ExecuteAsync(FunctionCall call, Attachment? attachment, AttachmentAllowance allowance,
        CancellationToken token, IInteractiveWebSession? session) => ExecuteAsync(call, attachment, allowance, token);
}
