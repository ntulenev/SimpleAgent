using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using SimpleAgent.Skills;

namespace SimpleAgent.Logic;

/// <summary>Runs a self-contained planning session with native todo, mode and context management.</summary>
public sealed class PlanRunner : IPlanRunner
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
        : this(client, options, store, SelectedSkill.Default) { }

    /// <summary>Connects the planner to the configured skill loader.</summary>
    /// <param name="client">The stateless planning provider.</param>
    /// <param name="options">The host's request limits.</param>
    /// <param name="store">The local checkpoint store when persistence is enabled.</param>
    /// <param name="skills">Reads explicitly selected instructions.</param>
    public PlanRunner(IChatClient client, IOptions<RunOptions> options, IAgentSessionStore? store, ISkillLoader skills)
    {
        ArgumentNullException.ThrowIfNull(skills);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);
        _skills = skills;
        _client = client;
        _store = store;
        _skillDirectory = options.Value.SkillDirectory;
        _maxTurns = options.Value.MaxTurns;
        _maxTokens = options.Value.MaxTokens;
        _contextTokens = options.Value.PlanContextTokens;
    }

    /// <inheritdoc/>
    public Task<string> PlanAsync(string question, CancellationToken token) =>
        AgentTelemetry.MeasureAsync(AgentTelemetry.PLAN, () => PlanCoreAsync(question, token));

    private async Task<string> PlanCoreAsync(string question, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        token.ThrowIfCancellationRequested();
        // Function invocation can request one extra answer after its iteration limit.
        // Count provider calls directly and reserve the last one for text only.
        string? skill = null;
        int remaining = _maxTurns;
        var budget = new TokenBudget(_maxTokens);
        var bounded = _client.AsBuilder().Use(async (messages, options, next, cancellation) =>
        {
            cancellation.ThrowIfCancellationRequested();
            budget.RequireCapacity();
            if (remaining <= 0)
            {
                throw new TurnLimitExceededException(_maxTurns);
            }
            if (skill is not null)
            {
                options = options?.Clone() ?? new ChatOptions();
                options.Instructions += skill;
            }
            if (--remaining == 0 && options is not null)
            {
                options = options.Clone();
                options.Tools = null;
                options.ToolMode = null;
            }
            // The default truncation strategy can evict the original goal before recent tool exchanges.
            var history = messages.ToList();
            if (!history.Any(message => message.Role == ChatRole.User && message.Text == question))
            {
                history.Insert(0, new ChatMessage(ChatRole.User, question));
            }
            var result = await AgentTelemetry.MeasureAsync(AgentTelemetry.MODEL,
                () => next.GetResponseAsync(history, options, cancellation));
            AgentTelemetry.RecordUsage(result.Usage?.TotalTokenCount);
            budget.Record(result.Usage?.TotalTokenCount);
            if (result.Messages.SelectMany(message => message.Contents).OfType<FunctionCallContent>().Any())
            {
                budget.RequireCapacity();
            }
            return result;
        }, null).Build();
        var agent = new HarnessAgent(bounded, new HarnessAgentOptions
        {
            Name = "SimpleAgentPlanner",
            HarnessInstructions = """
                Produce an actionable plan from the user's information. Do not execute the proposed actions.
                Track complex work with the todo list. Finish with ordered steps, dependencies and checks.
                State assumptions and open questions in the final answer.
                """,
            MaximumIterationsPerRequest = _maxTurns,
#pragma warning disable MAAI001
            AgentModeProviderOptions = new AgentModeProviderOptions { DisableModeSetTool = true },
            MaxContextWindowTokens = _contextTokens,
            MaxOutputTokens = RunOptions.PLAN_OUTPUT_TOKENS,
#pragma warning restore MAAI001
            DisableFileMemory = true,
            DisableAgentSkillsProvider = true,
            DisableWebSearch = true,
            DisableToolAutoApproval = true
        });
        using var telemetry = agent.GetService<OpenTelemetryAgent>();
        using var pipeline = agent.GetService<IChatClient>();
        var session = _store is null ? await agent.CreateSessionAsync(token) : await _store.OpenAsync(agent, token);
        if (_skillDirectory is not null)
        {
            skill = await _skills.LoadAsync(_skillDirectory, agent, session, token);
        }
        var response = await agent.RunAsync(question, session, cancellationToken: token);
        var last = response.Messages.LastOrDefault();
        if (last is null || last.Role != ChatRole.Assistant
            || last.Contents.Any(item => item is FunctionCallContent or ToolApprovalRequestContent))
        {
            throw new TurnLimitExceededException(_maxTurns);
        }
        if (string.IsNullOrWhiteSpace(last.Text))
        {
            throw new InvalidDataException("The model returned an empty plan.");
        }
        if (_store is not null)
        {
            await _store.SaveAsync(agent, session, token);
        }
        return last.Text;
    }

    // Application limits for the harness's ContextWindowCompactionStrategy.
    private readonly int _contextTokens;
    private readonly IChatClient _client;
    private readonly IAgentSessionStore? _store;
    private readonly ISkillLoader _skills;
    private readonly string? _skillDirectory;
    private readonly int _maxTurns;
    private readonly long? _maxTokens;
}
