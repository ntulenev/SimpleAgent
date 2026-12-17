using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Executes synchronous functions against the selected local documents.</summary>
public interface ILocalFunctionDispatcher
{
    /// <summary>Executes a permitted local call and returns its receipt.</summary>
    /// <param name="call">The requested operation.</param>
    /// <param name="attachment">Selected file, when present.</param>
    /// <param name="catalog">Known document handles.</param>
    /// <param name="token">Cancels local work.</param>
    /// <param name="requireTextHandle">Whether text access requires a document handle.</param>
    ToolExecution Execute(FunctionCall call, Attachment? attachment, DocumentCatalog? catalog,
        CancellationToken token = default, bool requireTextHandle = false);
}
