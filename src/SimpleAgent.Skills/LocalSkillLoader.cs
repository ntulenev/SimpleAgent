using Microsoft.Agents.AI;

namespace SimpleAgent.Skills;

/// <summary>Loads one explicitly selected instruction file through the framework's skill source.</summary>
public sealed class LocalSkillLoader : ISkillLoader
{
    /// <inheritdoc/>
    public string Preview(string directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        return LocalSkillManifest.Read(directory);
    }

    /// <inheritdoc/>
    public async Task<string> ResolveAsync(string directory, string preview,
        Microsoft.Extensions.AI.IChatClient client, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(client);
        RequireUnchanged(directory, preview);
        var agent = new ChatClientAgent(client);
        var session = await agent.CreateSessionAsync(token);
        var instructions = await LoadAsync(directory, agent, session, token);
        RequireUnchanged(directory, preview);
        return instructions;
    }

    private void RequireUnchanged(string directory, string preview)
    {
        if (Preview(directory) != preview)
        {
            throw new InvalidOperationException("The skill changed. Review it in Library and apply it again.");
        }
    }

    /// <inheritdoc/>
    public async Task<string> LoadAsync(string directory, AIAgent agent, AgentSession session,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(agent);
        ArgumentNullException.ThrowIfNull(session);
        var root = LocalSkillManifest.Validate(directory);
        using var source = new AgentFileSkillsSource(directory, options: new AgentFileSkillsSourceOptions
        {
            SearchDepth = SELECTED_DIRECTORY,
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

    private const int SELECTED_DIRECTORY = 1;
}
