using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using SimpleAgent.Skills;

namespace SimpleAgent.Logic;

/// <summary>Runs a self-contained planning session with native todo, mode and context management.</summary>
public sealed class PlanRunner : PlanningRunner
{
    /// <summary>Connects a client with local history to the validated turn budget.</summary>
    /// <param name="client">The stateless planning provider.</param>
    /// <param name="options">The host's request limits.</param>
    public PlanRunner(IChatClient client, IOptions<RunOptions> options) : this(client, options, null) { }

    /// <summary>Connects the planner to an optional session store.</summary>
    /// <param name="client">The stateless planning provider.</param>
    /// <param name="options">The host's request limits.</param>
    /// <param name="store">The local checkpoint store when persistence is enabled.</param>
    public PlanRunner(IChatClient client, IOptions<RunOptions> options, IAgentSessionStore? store)
        : this(client, options, store, LocalSkillLoaderFactory.Create()) { }

    /// <summary>Connects the planner to the configured skill loader.</summary>
    /// <param name="client">The stateless planning provider.</param>
    /// <param name="options">The host's request limits.</param>
    /// <param name="store">The local checkpoint store when persistence is enabled.</param>
    /// <param name="skills">Reads explicitly selected instructions.</param>
    public PlanRunner(IChatClient client, IOptions<RunOptions> options, IAgentSessionStore? store, ISkillLoader skills)
        : base(client, options, store, skills) { }
}
