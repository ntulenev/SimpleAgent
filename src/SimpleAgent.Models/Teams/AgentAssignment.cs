using System.Collections.Immutable;

namespace SimpleAgent.Models.Teams;

/// <summary>One non-recursive assignment in an ordered research plan.</summary>
public sealed record AgentAssignment
{
    /// <summary>Captures an instruction and the complete dependency set visible to its executor.</summary>
    /// <param name="id">Specialist slot in this plan.</param>
    /// <param name="role">Worker responsibility.</param>
    /// <param name="instruction">Bounded step text.</param>
    /// <param name="dependencies">Distinct earlier assignments whose results may be consulted.</param>
    public AgentAssignment(AgentId id, AgentRole role, string instruction, IEnumerable<AgentId> dependencies)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(instruction);
        ArgumentNullException.ThrowIfNull(dependencies);
        if (role is not (AgentRole.Researcher or AgentRole.DocumentAnalyst or AgentRole.DataAnalyst
            or AgentRole.WebResearcher or AgentRole.Writer))
        {
            throw new ArgumentOutOfRangeException(nameof(role));
        }
        Id = id;
        Role = role;
        Instruction = instruction;
        Dependencies = [.. dependencies];
        if (Dependencies.Any(parent => parent is null || parent.Step >= id.Step)
            || Dependencies.Distinct().Count() != Dependencies.Length)
        {
            throw new ArgumentException("Expected distinct earlier dependencies.", nameof(dependencies));
        }
    }

    /// <summary>Gets the position within the task.</summary>
    public AgentId Id { get; }
    /// <summary>Gets the assigned responsibility.</summary>
    public AgentRole Role { get; }
    /// <summary>Gets the instruction for this worker alone.</summary>
    public string Instruction { get; }
    /// <summary>Gets the results the worker is allowed to see.</summary>
    public ImmutableArray<AgentId> Dependencies { get; }
}
