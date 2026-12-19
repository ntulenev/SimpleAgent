using SimpleAgent.Models.Teams;

namespace SimpleAgent.Hosting;

/// <summary>Combines lifetime task limits with cumulative allowances for a single specialist.</summary>
internal static class TeamBudget
{
    internal static WorkBudget Remaining(WorkItem item, int step, AgentRole? role)
    {
        var parent = item.Budget;
        if (item.Research is not { Team: true } brief || role is null)
        {
            return parent;
        }
        bool control = role is AgentRole.Planner or AgentRole.Verifier or AgentRole.Critic;
        var attempts = item.Timeline.Where(row => control ? row.Role == role
            : !row.Planning && row.Step == step).ToArray();
        int reserve = role switch
        {
            AgentRole.Critic => 0,
            AgentRole.Writer => CRITIQUE,
            AgentRole.Verifier => REPORT_AND_CRITIQUE,
            _ => REVIEW_AND_REPORT
        };
        int requests = Math.Min(parent.Requests - reserve,
            (brief.AgentRequests ?? DEFAULT_REQUESTS) - attempts.Length);
        long tokens = Math.Min(parent.Tokens,
            (brief.AgentTokens ?? long.MaxValue) - attempts.Sum(row => row.Total ?? 0));
        int tools = Math.Min(parent.Tools, (brief.AgentTools ?? DEFAULT_TOOLS) - attempts.Sum(row => row.Tools));
        return new WorkBudget(requests, 0, tokens, 0, tools, 0);
    }

    internal static void Require(WorkBudget remaining)
    {
        if (remaining.Requests <= 0 || remaining.Tokens <= 0)
        {
            throw new AgentBudgetException();
        }
    }

    private const int CRITIQUE = 1;
    private const int REPORT_AND_CRITIQUE = CRITIQUE + 1;
    private const int REVIEW_AND_REPORT = REPORT_AND_CRITIQUE + 1;
    private const int DEFAULT_REQUESTS = 8;
    private const int DEFAULT_TOOLS = 12;
}
