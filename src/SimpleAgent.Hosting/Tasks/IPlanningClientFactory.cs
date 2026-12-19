using Microsoft.Extensions.AI;
using SimpleAgent.Models.Teams;

namespace SimpleAgent.Hosting;

/// <summary>Creates a disposable planning client over the host-owned provider.</summary>
internal interface IPlanningClientFactory
{
    /// <summary>Starts an independent, stateless planning scope.</summary>
    /// <param name="role">Selected specialist or null for a standard task.</param>
    IChatClient Create(AgentRole? role);
}
