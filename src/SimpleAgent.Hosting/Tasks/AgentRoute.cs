using SimpleAgent.Models.Teams;

namespace SimpleAgent.Hosting;

/// <summary>Records the approved non-secret model identity for one specialist.</summary>
/// <param name="Role">The dispatched responsibility.</param>
/// <param name="Provider">Responses provider or compatible API base address.</param>
/// <param name="Model">Provider-specific model identifier.</param>
public sealed record AgentRoute(AgentRole Role, string Provider, string Model);
