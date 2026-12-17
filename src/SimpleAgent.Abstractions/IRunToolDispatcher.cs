using SimpleAgent.Abstractions;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Logic;

/// <summary>Dispatches operations for one run and consumes its clarification channel.</summary>
public interface IRunToolDispatcher
{
    /// <summary>Gets whether interactive clarification is available.</summary>
    bool CanClarify { get; }

    /// <summary>Executes a function exposed for the current model turn.</summary>
    /// <param name="turn">Allowed tools and current task input.</param>
    /// <param name="call">The requested operation.</param>
    /// <param name="allowance">Remaining document access.</param>
    /// <param name="webSession">The optional interactive browser.</param>
    /// <param name="token">Cancels dispatch.</param>
    Task<ToolExecution> ExecuteAsync(AgentTask turn, FunctionCall call, AttachmentAllowance allowance,
        IInteractiveWebSession? webSession, CancellationToken token);
}
