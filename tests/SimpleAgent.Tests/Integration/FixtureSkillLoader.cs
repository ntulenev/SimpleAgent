using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using SimpleAgent.Skills;

namespace SimpleAgent.Tests;

internal sealed class FixtureSkillLoader : ISkillLoader
{
    public string Preview(string directory) => throw new NotSupportedException();

    public Task<string> ResolveAsync(string directory, string preview, IChatClient client, CancellationToken token) =>
        throw new NotSupportedException();

    public Task<string> LoadAsync(string directory, AIAgent agent, AgentSession session, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Directory = directory;
        return Task.FromResult("Compare the offline totals.");
    }

    internal string? Directory { get; private set; }
}
