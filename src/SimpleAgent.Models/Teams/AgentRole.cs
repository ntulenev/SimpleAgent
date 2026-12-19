namespace SimpleAgent.Models.Teams;

/// <summary>Responsibility assigned by the research supervisor.</summary>
public enum AgentRole
{
    /// <summary>Owns the plan, permissions and lifetime budget.</summary>
    Supervisor,
    /// <summary>Decomposes the approved goal.</summary>
    Planner,
    /// <summary>Investigates a general question.</summary>
    Researcher,
    /// <summary>Extracts evidence from a selected document.</summary>
    DocumentAnalyst,
    /// <summary>Queries structured data and computes results.</summary>
    DataAnalyst,
    /// <summary>Retrieves evidence from permitted web sources.</summary>
    WebResearcher,
    /// <summary>Checks committed evidence against the brief.</summary>
    Verifier,
    /// <summary>Synthesizes reviewed results.</summary>
    Writer,
    /// <summary>Audits the final report.</summary>
    Critic
}
