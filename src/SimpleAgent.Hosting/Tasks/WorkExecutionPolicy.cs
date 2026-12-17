using SimpleAgent.Logic;

namespace SimpleAgent.Hosting;

/// <summary>Retains the maximum permissions granted to a saved plan across hosts and restarts.</summary>
internal sealed class WorkExecutionPolicy
{
    internal static WorkExecutionPolicy Capture(RunOptions run, WorkExecutionPolicy? saved = null)
    {
        var current = run.AgentPolicies;
        var prior = saved?.Permissions;
        return new WorkExecutionPolicy
        {
            Permissions = new AgentPolicies
            {
                WebSearch = Strictest(current.WebSearch, prior?.WebSearch),
                WebRead = Strictest(current.WebRead, prior?.WebRead),
                FileRead = Strictest(current.FileRead, prior?.FileRead),
                FileWrite = ToolPermission.Deny,
                ExternalMcp = Strictest(current.ExternalMcp, prior?.ExternalMcp),
                MaxToolCalls = Minimum(current.MaxToolCalls, prior?.MaxToolCalls)
            },
            MaxTurns = Minimum(run.MaxTurns, saved?.MaxTurns),
            MaxTokens = run.MaxTokens is { } tokens && saved?.MaxTokens is { } previous
                ? Math.Min(tokens, previous) : run.MaxTokens ?? saved?.MaxTokens,
            MaxExternalTools = Minimum(run.MaxExternalTools, saved?.MaxExternalTools)
        };
    }

    internal bool IsValid => Permissions is { MaxToolCalls: null or > 0 }
        && Enum.IsDefined(Permissions.WebSearch) && Enum.IsDefined(Permissions.WebRead)
        && Enum.IsDefined(Permissions.FileRead) && Enum.IsDefined(Permissions.FileWrite)
        && Enum.IsDefined(Permissions.ExternalMcp) && MaxTurns is null or > 0
        && MaxTokens is null or > 0 && MaxExternalTools is null or > 0;

    internal RunOptions ForStep(WorkBudget budget, int maxTurns, int tools, bool external, bool web)
    {
        return new RunOptions
        {
            MaxExternalTools = MaxExternalTools,
            MaxTurns = Math.Min(budget.Requests, Math.Min(MaxTurns ?? maxTurns, maxTurns)),
            MaxTokens = budget.Tokens,
            AgentPolicies = new AgentPolicies
            {
                FileRead = Permissions.FileRead,
                FileWrite = ToolPermission.Deny,
                ExternalMcp = !external ? ToolPermission.Deny : Permissions.ExternalMcp,
                WebSearch = web ? Permissions.WebSearch : ToolPermission.Deny,
                WebRead = web ? Permissions.WebRead : ToolPermission.Deny,
                MaxToolCalls = Math.Max(1, tools)
            }
        };
    }

    private static ToolPermission Strictest(ToolPermission current, ToolPermission? prior) => (current, prior) switch
    {
        (ToolPermission.Allow, null or ToolPermission.Allow) => ToolPermission.Allow,
        (ToolPermission.RequireApproval, null or ToolPermission.Allow or ToolPermission.RequireApproval)
            or (ToolPermission.Allow, ToolPermission.RequireApproval) => ToolPermission.RequireApproval,
        _ => ToolPermission.Deny
    };

    private static int? Minimum(int? current, int? prior) =>
        current is null ? prior : prior is null ? current : Math.Min(current.Value, prior.Value);

    /// <summary>Gets the combined tool permissions.</summary>
    public required AgentPolicies Permissions { get; init; }

    /// <summary>Gets the per-step turn limit, absent on plans created before version 3.1.14.</summary>
    public int? MaxTurns { get; init; }

    /// <summary>Gets the cumulative token ceiling across task steps.</summary>
    public long? MaxTokens { get; init; }

    /// <summary>Gets the maximum number of external functions advertised per turn.</summary>
    public int? MaxExternalTools { get; init; }
}
