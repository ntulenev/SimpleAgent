using System.Collections.Immutable;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Models.Turns;

/// <summary>A complete batch of local results ready to resume one specific response.</summary>
public sealed class ToolContinuation
{
    /// <summary>Requires one result for every pending call in the response.</summary>
    /// <param name="turn">The model turn awaiting results.</param>
    /// <param name="outputs">The completed local calls.</param>
    public ToolContinuation(ModelTurn turn, IEnumerable<ToolExecution> outputs)
    {
        ArgumentNullException.ThrowIfNull(turn);
        ArgumentNullException.ThrowIfNull(outputs);
        Outputs = [.. outputs];
        var pending = turn.Calls.ToHashSet();
        if (pending.Count == 0 || Outputs.Length != pending.Count
            || Outputs.Any(result => result is null || !pending.Remove(result.Call)))
        {
            throw new ArgumentException("Supply exactly one result per pending tool call.", nameof(outputs));
        }

        PreviousResponse = turn.Id;
    }

    /// <summary>Gets the model response to resume.</summary>
    public ResponseId PreviousResponse { get; }
    /// <summary>Gets the correlated tool outputs.</summary>
    public ImmutableArray<ToolExecution> Outputs { get; }
}
