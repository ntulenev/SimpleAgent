using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Abstractions;

/// <summary>Exchanges a task or correlated local outputs for one model turn.</summary>
public interface IModelClient
{
    /// <summary>Obtains the next complete turn.</summary>
    /// <param name="task">The question and permitted tools.</param>
    /// <param name="continuation">The previous turn's outputs, or null for a new task.</param>
    /// <param name="token">Cancels the request and its response stream.</param>
    Task<ModelTurn> SendAsync(AgentTask task, ToolContinuation? continuation, CancellationToken token);
}
