using System.Collections.Immutable;
using SimpleAgent.Models.Tasks;

namespace SimpleAgent.Models.Teams;

/// <summary>Immutable handoff from an accepted specialist step.</summary>
public sealed record AgentResult
{
    /// <summary>Associates a published result with stable references to the original observations.</summary>
    /// <param name="assignment">Executed assignment.</param>
    /// <param name="answer">Accepted response.</param>
    /// <param name="sources">Source references used in claims.</param>
    public AgentResult(AgentAssignment assignment, string answer, IEnumerable<SourceId> sources)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        ArgumentException.ThrowIfNullOrWhiteSpace(answer);
        ArgumentNullException.ThrowIfNull(sources);
        Assignment = assignment;
        Answer = answer;
        Sources = [.. sources.Distinct()];
        if (Sources.Any(source => source is null))
        {
            throw new ArgumentException("Invalid source reference.", nameof(sources));
        }
    }

    /// <summary>Gets the completed assignment.</summary>
    public AgentAssignment Assignment { get; }
    /// <summary>Gets the accepted text.</summary>
    public string Answer { get; }
    /// <summary>Gets distinct source references in first-use order.</summary>
    public ImmutableArray<SourceId> Sources { get; }
}
