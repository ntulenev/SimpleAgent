using SimpleAgent.Models.Teams;

namespace SimpleAgent.Hosting;

/// <summary>Validates trusted API overrides by specialist name at startup.</summary>
internal sealed class TeamRoutingOptions
{
    internal bool IsValid => Routes.All(entry => Enum.TryParse<AgentRole>(entry.Key, true, out var role)
        && Enum.IsDefined(role) && role != AgentRole.Supervisor
        && entry.Key.Equals(role.ToString(), StringComparison.OrdinalIgnoreCase)
        && entry.Value is { IsValid: true });

    /// <summary>Gets the role overrides configured by the host.</summary>
    public Dictionary<string, SpecialistOptions> Routes { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}
