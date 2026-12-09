using SimpleAgent.Models.Tables;

namespace SimpleAgent.Abstractions;

/// <summary>Executes bounded read-only queries over opened worksheet ranges.</summary>
public interface IWorksheetQueryReader
{
    /// <summary>Runs a query in a new isolated database and returns the projected rows.</summary>
    /// <param name="query">The statement and its input ranges.</param>
    /// <param name="token">Cancellation of the agent task.</param>
    WorksheetQueryResult Execute(WorksheetQuery query, CancellationToken token);
}
