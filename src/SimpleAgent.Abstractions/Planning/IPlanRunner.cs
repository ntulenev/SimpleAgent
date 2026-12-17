namespace SimpleAgent.Logic;

/// <summary>Builds a plan in a fresh or explicitly resumed session without research tools.</summary>
public interface IPlanRunner
{
    /// <summary>Returns a completed plan from a new or explicitly resumed harness session.</summary>
    /// <param name="question">The goal and constraints supplied by the user.</param>
    /// <param name="token">Cancels planning and active model calls.</param>
    Task<string> PlanAsync(string question, CancellationToken token);
}
