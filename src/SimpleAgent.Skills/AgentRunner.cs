using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Skills;

namespace SimpleAgent.Logic;

/// <summary>Coordinates model turns and local tools until the task yields a final answer.</summary>
public sealed class AgentRunner : ResearchRunner
{
    /// <summary>Connects the run policy to the session's model, tools and progress observer.</summary>
    /// <param name="client">The model provider.</param>
    /// <param name="tools">The local function dispatcher.</param>
    /// <param name="observer">The session's lifecycle observer.</param>
    /// <param name="options">The validated turn budget.</param>
    /// <param name="logger">The run diagnostics logger.</param>
    public AgentRunner(IModelClient client, ILocalTools tools, IRunObserver observer, IOptions<RunOptions> options,
        ILogger<AgentRunner> logger)
        : this(client, tools, observer, options, logger, LocalSkillLoaderFactory.Create()) { }

    /// <summary>Reserves one request for an isolated specialist after the research harness finishes.</summary>
    /// <param name="client">The research model provider.</param>
    /// <param name="tools">The research tool dispatcher.</param>
    /// <param name="observer">The shared lifecycle observer.</param>
    /// <param name="options">The total budget across the two agents.</param>
    /// <param name="logger">The run diagnostics logger.</param>
    /// <param name="reviewer">The stateless reviewer with no tools.</param>
    public AgentRunner(IModelClient client, ILocalTools tools, IRunObserver observer, IOptions<RunOptions> options,
        ILogger<AgentRunner> logger, IReviewAgent reviewer)
        : this(client, tools, observer, options, logger, LocalSkillLoaderFactory.Create(), reviewer)
    {
        ArgumentNullException.ThrowIfNull(reviewer);
    }

    /// <summary>Connects a single research invocation to its durable journal.</summary>
    /// <param name="client">The model provider.</param>
    /// <param name="tools">The local function dispatcher.</param>
    /// <param name="observer">The lifecycle observer.</param>
    /// <param name="options">The validated run limits.</param>
    /// <param name="logger">The run diagnostics logger.</param>
    /// <param name="journal">The journal scoped to the current invocation.</param>
    public AgentRunner(IModelClient client, ILocalTools tools, IRunObserver observer, IOptions<RunOptions> options,
        ILogger<AgentRunner> logger, IRunJournal journal)
        : this(client, tools, observer, options, logger, LocalSkillLoaderFactory.Create(), journal: journal)
    {
        ArgumentNullException.ThrowIfNull(journal);
    }

    /// <summary>Connects a hosted run to its selected skill source and optional run modes.</summary>
    /// <param name="client">The model provider.</param>
    /// <param name="tools">The local function dispatcher.</param>
    /// <param name="observer">The lifecycle observer.</param>
    /// <param name="options">The validated run limits.</param>
    /// <param name="logger">The run diagnostics logger.</param>
    /// <param name="skills">Reads explicitly selected instructions.</param>
    /// <param name="reviewer">The reviewer when team mode is active.</param>
    /// <param name="journal">The journal when checkpoints are enabled.</param>
    public AgentRunner(IModelClient client, ILocalTools tools, IRunObserver observer, IOptions<RunOptions> options,
        ILogger<AgentRunner> logger, ISkillLoader skills, IReviewAgent? reviewer = null, IRunJournal? journal = null)
        : this(client, tools, observer, options, logger, RunToolDispatcherFactory.Default, skills, reviewer, journal)
    {
    }

    /// <summary>Connects a hosted run to its selected skill source and optional run modes.</summary>
    /// <param name="client">The model provider.</param>
    /// <param name="tools">The local function dispatcher.</param>
    /// <param name="observer">The lifecycle observer.</param>
    /// <param name="options">The validated run limits.</param>
    /// <param name="logger">The run diagnostics logger.</param>
    /// <param name="skills">Reads explicitly selected instructions.</param>
    /// <param name="dispatchers">Creates isolated tool dispatchers.</param>
    /// <param name="reviewer">The reviewer when team mode is active.</param>
    /// <param name="journal">The journal when checkpoints are enabled.</param>
    public AgentRunner(IModelClient client, ILocalTools tools, IRunObserver observer, IOptions<RunOptions> options,
        ILogger<AgentRunner> logger, IRunToolDispatcherFactory dispatchers,
        ISkillLoader skills, IReviewAgent? reviewer = null, IRunJournal? journal = null)
        : base(client, tools, observer, options, logger, dispatchers, skills, reviewer, journal) { }
}
