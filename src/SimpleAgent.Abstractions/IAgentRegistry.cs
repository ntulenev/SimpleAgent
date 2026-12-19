using SimpleAgent.Models.Teams;

namespace SimpleAgent.Abstractions;

/// <summary>Resolves the host's trusted roles without consulting model output.</summary>
public interface IAgentRegistry
{
    /// <summary>Returns the registered capabilities or rejects an unknown role.</summary>
    /// <param name="role">The requested responsibility.</param>
    AgentProfile Resolve(AgentRole role);
}
