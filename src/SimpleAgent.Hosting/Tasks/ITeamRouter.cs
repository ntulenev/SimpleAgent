using System.Collections.Immutable;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using SimpleAgent.Models.Teams;
using SimpleAgent.OpenAI;

namespace SimpleAgent.Hosting;

/// <summary>Resolves clients only from host settings and supplies their non-secret checkpoint identities.</summary>
internal interface ITeamRouter
{
    /// <summary>Gets the configured overrides in role order.</summary>
    ImmutableArray<AgentRoute> Routes { get; }

    /// <summary>Looks up a trusted client and matching request settings.</summary>
    /// <param name="role">Selected role, or null for the primary provider.</param>
    (IChatClient Client, IOptions<OpenAiOptions> Settings) Resolve(AgentRole? role);
}
