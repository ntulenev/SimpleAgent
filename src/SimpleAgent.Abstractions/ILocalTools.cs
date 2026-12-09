using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Abstractions;

/// <summary>Executes a requested local function against the selected document and calculator.</summary>
public interface ILocalTools
{
    /// <summary>Returns the completed call or a recoverable tool error.</summary>
    /// <param name="call">The requested function and its arguments.</param>
    /// <param name="attachment">The document available to this task.</param>
    ToolExecution Execute(FunctionCall call, Attachment? attachment);
}
