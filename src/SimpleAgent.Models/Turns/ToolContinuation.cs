using System.Collections.Immutable;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Models.Turns;

/// <summary>Continues a response with its local tool results or retries a failed hosted search.</summary>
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

        Origin = turn;
    }

    private ToolContinuation(ModelTurn turn)
    {
        Origin = turn;
        Outputs = [];
    }

    /// <summary>Continues a failed hosted search response with no pending local calls.</summary>
    /// <param name="turn">The model turn whose hosted searches failed.</param>
    public static ToolContinuation RetrySearch(ModelTurn turn)
    {
        ArgumentNullException.ThrowIfNull(turn);
        if (!turn.Calls.IsEmpty || !turn.AllSearchesFailed)
        {
            throw new ArgumentException("Expected failed hosted searches with no pending local calls.", nameof(turn));
        }

        return new ToolContinuation(turn);
    }

    /// <summary>Gets the model turn being continued.</summary>
    public ModelTurn Origin { get; }
    /// <summary>Gets the correlated tool outputs.</summary>
    public ImmutableArray<ToolExecution> Outputs { get; }
    /// <summary>Gets whether the continuation requests another hosted search.</summary>
    public bool IsSearchRetry => Outputs.IsEmpty;
}
