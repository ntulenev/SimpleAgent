namespace SimpleAgent.Hosting;

/// <summary>Stops a specialist before it can consume another role's reserved budget.</summary>
internal sealed class AgentBudgetException : InvalidOperationException
{
    internal AgentBudgetException() : base("Specialist budget exhausted. Review the plan before continuing.")
    {
    }
}
