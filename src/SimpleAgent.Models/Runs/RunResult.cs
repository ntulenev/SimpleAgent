using System.Collections.Immutable;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Models.Runs;

/// <summary>The final model answer and the evidence accumulated during its run.</summary>
public sealed class RunResult
{
    /// <summary>Snapshots a finished run once the model has no pending work.</summary>
    /// <param name="final">The terminal model turn.</param>
    /// <param name="turns">The total number of model requests.</param>
    /// <param name="executions">All attempted local tools in execution order.</param>
    /// <param name="sources">The sources collected across all turns.</param>
    /// <param name="tokens">Total reported tokens, or null when any turn omitted usage.</param>
    public RunResult(ModelTurn final, int turns, IEnumerable<ToolExecution> executions,
        IEnumerable<SourceCitation> sources, long? tokens)
    {
        ArgumentNullException.ThrowIfNull(final);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(turns);
        ArgumentNullException.ThrowIfNull(executions);
        ArgumentNullException.ThrowIfNull(sources);
        if (!final.Calls.IsEmpty || tokens < 0)
        {
            throw new ArgumentException("A finished run requires a final answer and valid usage.");
        }

        Answer = final.Answer;
        Turns = turns;
        Executions = [.. executions];
        if (Executions.Contains(null!))
        {
            throw new ArgumentException("A tool execution cannot be null.", nameof(executions));
        }

        Sources = [.. sources];
        if (Sources.Contains(null!))
        {
            throw new ArgumentException("A source citation cannot be null.", nameof(sources));
        }

        Tokens = tokens;
    }

    /// <summary>Gets the final visible answer.</summary>
    public string Answer { get; }
    /// <summary>Gets the number of completed requests.</summary>
    public int Turns { get; }
    /// <summary>Gets the ordered local tool attempts.</summary>
    public ImmutableArray<ToolExecution> Executions { get; }
    /// <summary>Gets all cited sources.</summary>
    public ImmutableArray<SourceCitation> Sources { get; }
    /// <summary>Gets total reported token usage.</summary>
    public long? Tokens { get; }
}
