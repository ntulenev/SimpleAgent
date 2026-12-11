using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Abstractions;

/// <summary>Obtains a user's reply to a question during an active run.</summary>
public interface IUserClarification
{
    /// <summary>Prompts the user and returns the reply correlated with the model's call.</summary>
    /// <param name="call">The clarification request from the model.</param>
    /// <param name="token">Cancels the wait for the user.</param>
    Task<ToolExecution> AskAsync(FunctionCall call, CancellationToken token);
}
