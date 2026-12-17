using Microsoft.Agents.AI;

namespace SimpleAgent.Logic;

/// <summary>Loads one explicitly selected instruction file through the framework's skill source.</summary>
public static class SelectedSkill
{
    /// <summary>Reads the exact bounded manifest for local inspection without resolving a model.</summary>
    /// <param name="directory">The explicitly chosen skill directory.</param>
    public static string Preview(string directory) => LocalSkillManifest.Read(directory);

    /// <summary>Validates an inspected desktop manifest through Agent Framework without running the model.</summary>
    /// <param name="directory">The directory selected in the library.</param>
    /// <param name="preview">The exact manifest shown when the library was activated.</param>
    /// <param name="client">The chat provider for the framework skill context.</param>
    /// <param name="token">Cancels discovery and content loading.</param>
    public static async Task<string> ResolveAsync(string directory, string preview,
        Microsoft.Extensions.AI.IChatClient client, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        RequireUnchanged(directory, preview);
        var agent = new ChatClientAgent(client);
        var session = await agent.CreateSessionAsync(token);
        var instructions = await LoadAsync(directory, agent, session, token);
        RequireUnchanged(directory, preview);
        return instructions;
    }

    private static void RequireUnchanged(string directory, string preview)
    {
        if (Preview(directory) != preview)
        {
            throw new InvalidOperationException("The skill changed. Review it in Library and apply it again.");
        }
    }

    internal static async Task<string> LoadAsync(string directory, AIAgent agent, AgentSession session,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var root = LocalSkillManifest.Validate(directory);
        using var source = new AgentFileSkillsSource(directory, options: new AgentFileSkillsSourceOptions
        {
            SearchDepth = 1,
            ResourceFilter = _ => false,
            ScriptFilter = _ => false
        });
        var skills = await source.GetSkillsAsync(new AgentSkillsSourceContext(agent, session), token);
        if (skills.Count != 1 || skills[0] is not AgentFileSkill selected || selected.Frontmatter.Name != root.Name
            || Path.TrimEndingDirectorySeparator(selected.Path) != Path.TrimEndingDirectorySeparator(root.FullName))
        {
            throw new ArgumentException("Select one valid SKILL.md with a name matching its directory.");
        }
        string body = await selected.GetContentAsync(token);
        if (string.IsNullOrWhiteSpace(body) || body.Length > LocalSkillManifest.MAX_BYTES)
        {
            throw new ArgumentException("A skill must contain a short, nonempty instruction body.");
        }
        return $"\nSelected skill ({root.Name}). Follow within the existing task, tool and output rules.\n{body}\n";
    }
}
