using SimpleAgent.Logic;

namespace SimpleAgent.Hosting;

/// <summary>Computes the remaining whole-task allowance from the latest committed charges.</summary>
internal readonly record struct WorkBudget
{
    internal WorkBudget(WorkItem item)
    {
        var limits = item.Limits;
        var policy = item.Policy;
        int tools = ToolLimit(limits, policy?.Permissions);
        Tools = Math.Max(0, tools - item.Tools);
        Requests = limits.MaxRequests - item.Requests;
        Tokens = Math.Min(limits.MaxTokens, policy?.MaxTokens ?? limits.MaxTokens) - item.Tokens;
    }

    internal static int ToolLimit(WorkOptions limits, AgentPolicies? policy) =>
        Math.Min(limits.MaxTools, policy?.MaxToolCalls ?? limits.MaxTools);

    internal int Tools { get; }
    internal int Requests { get; }
    internal long Tokens { get; }
}
