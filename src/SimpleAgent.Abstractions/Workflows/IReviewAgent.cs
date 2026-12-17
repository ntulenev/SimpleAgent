using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Logic;

/// <summary>Reviews the research handoff without continuing the worker session.</summary>
public interface IReviewAgent
{
    /// <summary>Produces a single independent final response.</summary>
    /// <param name="task">The original question and answer format.</param>
    /// <param name="draft">The research result with tool receipts and sources.</param>
    /// <param name="token">Cancels the review.</param>
    Task<ModelTurn> ReviewAsync(AgentTask task, RunResult draft, CancellationToken token);
}
