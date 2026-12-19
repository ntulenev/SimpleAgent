using Microsoft.Extensions.AI;
using SimpleAgent.Models.Teams;
using SimpleAgent.OpenAI;

namespace SimpleAgent.Hosting;

/// <summary>Scopes planning timeouts to one operation without disposing the shared transport.</summary>
internal sealed class PlanningClientFactory : IPlanningClientFactory
{
    /// <summary>Captures the trusted host routing table.</summary>
    /// <param name="router">The shared specialist providers.</param>
    public PlanningClientFactory(ITeamRouter router)
    {
        ArgumentNullException.ThrowIfNull(router);
        _router = router;
    }

    /// <inheritdoc/>
    public IChatClient Create(AgentRole? role)
    {
        var route = _router.Resolve(role);
        return new PlanningChatClient(route.Client, route.Settings);
    }

    private readonly ITeamRouter _router;
}
