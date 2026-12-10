using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Abstractions;

/// <summary>Exposes functions from a connection owned by the current run.</summary>
public interface IExternalTools
{
    /// <summary>Gets the functions available on this connection.</summary>
    IReadOnlyList<ExternalToolDefinition> Definitions { get; }

    /// <summary>Executes one function against its original server.</summary>
    /// <param name="call">The model's function name, arguments and correlation ID.</param>
    /// <param name="token">Cancels the pending tool call.</param>
    Task<ToolExecution> ExecuteAsync(FunctionCall call, CancellationToken token);
}
