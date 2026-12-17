using SimpleAgent.Logic;

namespace SimpleAgent.Hosting;

/// <summary>Identifies a worker and the host restrictions that must hold before reserving a scheduled run.</summary>
/// <param name="Owner">Provider, model and verified account for this dispatch.</param>
/// <param name="Workflow">Whether every plan must support workflow mode.</param>
/// <param name="Files">Whether autonomous reads are permitted.</param>
/// <param name="ConnectorId">Fingerprint of the available MCP configuration, if permitted.</param>
internal sealed record ScheduleTarget(ProviderIdentity Owner, bool Workflow, bool Files, string? ConnectorId)
{
    internal static ScheduleTarget From(ProviderIdentity owner, RunOptions run, string? connectorId) =>
        new(owner, run.UseWorkflow, run.AgentPolicies.FileRead == ToolPermission.Allow,
            run.AgentPolicies.ExternalMcp == ToolPermission.Deny ? null : connectorId);
}
