using System.Collections.Immutable;

namespace SimpleAgent.Models.Teams;

/// <summary>Defines a specialist's instructions and upper bound on advertised capabilities.</summary>
public sealed record AgentProfile
{
    /// <summary>Freezes a role's tool allowlist.</summary>
    /// <param name="role">The registered responsibility.</param>
    /// <param name="instructions">Directions for this role.</param>
    /// <param name="tools">Allowed tool names before applying task restrictions.</param>
    public AgentProfile(AgentRole role, string instructions, IEnumerable<string> tools)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentException.ThrowIfNullOrWhiteSpace(instructions);
        if (!Enum.IsDefined(role))
        {
            throw new ArgumentOutOfRangeException(nameof(role));
        }
        Role = role;
        Instructions = instructions;
        Tools = tools.ToImmutableHashSet(StringComparer.Ordinal);
    }

    /// <summary>Gets the registered responsibility.</summary>
    public AgentRole Role { get; }

    /// <summary>Gets the instructions for the isolated session.</summary>
    public string Instructions { get; }

    /// <summary>Gets the permitted tool names.</summary>
    public ImmutableHashSet<string> Tools { get; }
}
