using System.Collections.Immutable;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Models.Runs;

/// <summary>The final model answer and the evidence accumulated during its run.</summary>
public sealed class RunResult
{
    /// <summary>Snapshots a finished run once the model has no pending work.</summary>
    /// <param name="final">The terminal model turn.</param>
    /// <param name="history">Each earlier turn continued with tool results or a search retry.</param>
    public RunResult(ModelTurn final, IEnumerable<ToolContinuation> history)
    {
        ArgumentNullException.ThrowIfNull(final);
        ArgumentNullException.ThrowIfNull(history);
        if (!final.Calls.IsEmpty)
        {
            throw new ArgumentException("A finished run cannot have pending calls.", nameof(final));
        }

        if (string.IsNullOrWhiteSpace(final.Answer))
        {
            throw new ArgumentException("A finished run requires an answer.", nameof(final));
        }

        var executions = ImmutableArray.CreateBuilder<ToolExecution>();
        var sources = new HashSet<SourceCitation>();
        long? tokens = final.Tokens;
        int turns = 1;
        foreach (var step in history)
        {
            ArgumentNullException.ThrowIfNull(step);
            executions.AddRange(step.Outputs);
            sources.UnionWith(step.Origin.Sources);
            foreach (var result in step.Outputs)
            {
                if (result.EntityPath is { } path)
                {
                    sources.UnionWith(path.Sources);
                }
                else if (result.DocumentSource is { } source)
                {
                    sources.Add(source);
                }
            }
            tokens += step.Origin.Tokens;
            turns++;
        }

        sources.UnionWith(final.Sources);
        Answer = final.Answer;
        FinalResponse = final.Id;
        Turns = turns;
        Executions = executions.ToImmutable();
        Sources = [.. sources];
        Tokens = tokens;
    }

    /// <summary>Gets the final visible answer.</summary>
    public string Answer { get; }
    /// <summary>Gets the final response identifier for continuing a chat session.</summary>
    public ResponseId FinalResponse { get; }
    /// <summary>Gets the number of completed requests.</summary>
    public int Turns { get; }
    /// <summary>Gets the ordered local tool attempts.</summary>
    public ImmutableArray<ToolExecution> Executions { get; }
    /// <summary>Gets all cited sources.</summary>
    public ImmutableArray<SourceCitation> Sources { get; }
    /// <summary>Gets total reported token usage.</summary>
    public long? Tokens { get; }
}
