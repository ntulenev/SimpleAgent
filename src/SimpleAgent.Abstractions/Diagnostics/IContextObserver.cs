using SimpleAgent.Models.Runs;

namespace SimpleAgent.OpenAI;

/// <summary>Receives a text-free estimate for an outgoing or rejected research request.</summary>
public interface IContextObserver
{
    /// <summary>Reports visible input and reserved output independently of billed usage.</summary>
    /// <param name="budget">The local context measurement before transport.</param>
    void ContextMeasured(ContextBudget budget);
}
