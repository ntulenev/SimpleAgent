using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Abstractions;

/// <summary>Combines an indexed chat's local retrieval channel with any existing external tools.</summary>
public interface ILibraryTools : IExternalTools
{
    /// <summary>Reads evidence only from the library approved for this run.</summary>
    /// <param name="call">The requested library operation.</param>
    /// <param name="token">Cancels lookup and document verification.</param>
    Task<ToolExecution> RetrieveAsync(FunctionCall call, CancellationToken token);
}
