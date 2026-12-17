using Microsoft.Agents.AI;

namespace SimpleAgent.Skills;

/// <summary>Loads one explicitly selected manifest for preview or use in an agent session.</summary>
public interface ISkillLoader
{
    /// <summary>Reads the exact bounded manifest for local inspection without resolving a model.</summary>
    /// <param name="directory">The explicitly chosen skill directory.</param>
    string Preview(string directory);

    /// <summary>Validates an inspected desktop manifest through Agent Framework without running the model.</summary>
    /// <param name="directory">The directory selected in the library.</param>
    /// <param name="preview">The exact manifest shown when the library was activated.</param>
    /// <param name="client">The chat provider for the framework skill context.</param>
    /// <param name="token">Cancels discovery and content loading.</param>
    Task<string> ResolveAsync(string directory, string preview,
        Microsoft.Extensions.AI.IChatClient client, CancellationToken token);

    /// <summary>Loads the selected instructions within a newly initialized framework session.</summary>
    /// <param name="directory">The explicitly selected directory.</param>
    /// <param name="agent">The active harness.</param>
    /// <param name="session">The session for skill discovery.</param>
    /// <param name="token">Cancels discovery and content loading.</param>
    Task<string> LoadAsync(string directory, AIAgent agent, AgentSession session, CancellationToken token);
}
