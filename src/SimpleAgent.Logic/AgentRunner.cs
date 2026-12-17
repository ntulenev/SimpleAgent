using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using SimpleAgent.Skills;

namespace SimpleAgent.Logic;

/// <summary>Coordinates model turns and local tools until the task yields a final answer.</summary>
public sealed class AgentRunner : IAgentRunner
{
    /// <summary>Connects the run policy to the session's model, tools and progress observer.</summary>
    /// <param name="client">The model provider.</param>
    /// <param name="tools">The local function dispatcher.</param>
    /// <param name="observer">The session's lifecycle observer.</param>
    /// <param name="options">The validated turn budget.</param>
    /// <param name="logger">The run diagnostics logger.</param>
    public AgentRunner(IModelClient client, ILocalTools tools, IRunObserver observer, IOptions<RunOptions> options,
        ILogger<AgentRunner> logger)
        : this(client, tools, observer, options, logger, SelectedSkill.Default) { }

    /// <summary>Reserves one request for an isolated specialist after the research harness finishes.</summary>
    /// <param name="client">The research model provider.</param>
    /// <param name="tools">The research tool dispatcher.</param>
    /// <param name="observer">The shared lifecycle observer.</param>
    /// <param name="options">The total budget across the two agents.</param>
    /// <param name="logger">The run diagnostics logger.</param>
    /// <param name="reviewer">The stateless reviewer with no tools.</param>
    public AgentRunner(IModelClient client, ILocalTools tools, IRunObserver observer, IOptions<RunOptions> options,
        ILogger<AgentRunner> logger, IReviewAgent reviewer) : this(client, tools, observer, options, logger)
    {
        ArgumentNullException.ThrowIfNull(reviewer);
        _reviewer = reviewer;
    }

    /// <summary>Connects a single research invocation to its durable journal.</summary>
    /// <param name="client">The model provider.</param>
    /// <param name="tools">The local function dispatcher.</param>
    /// <param name="observer">The lifecycle observer.</param>
    /// <param name="options">The validated run limits.</param>
    /// <param name="logger">The run diagnostics logger.</param>
    /// <param name="journal">The journal scoped to the current invocation.</param>
    public AgentRunner(IModelClient client, ILocalTools tools, IRunObserver observer, IOptions<RunOptions> options,
        ILogger<AgentRunner> logger, IRunJournal journal) : this(client, tools, observer, options, logger)
    {
        ArgumentNullException.ThrowIfNull(journal);
        _journal = journal;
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
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(skills);
        if (!options.Value.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Invalid model turn budget.");
        }

        _skills = skills;
        _reviewer = reviewer;
        _journal = journal;
        _client = client;
        _tools = tools;
        _observer = observer;
        _useWorkflow = options.Value.UseWorkflow;
        _skillDirectory = options.Value.SkillDirectory;
        _maxTurns = options.Value.MaxTurns;
        _maxTokens = options.Value.MaxTokens;
        _maxExternalTools = options.Value.MaxExternalTools;
        _policies = options.Value.AgentPolicies;
        _logger = logger;
    }

    /// <summary>Runs a task and returns the final answer and its observed evidence.</summary>
    /// <param name="task">The user's question and available tools.</param>
    /// <param name="token">Cancels model requests and pending local work.</param>
    public Task<RunResult> RunAsync(AgentTask task, CancellationToken token) => RunAsync(task, token, null);

    /// <summary>Runs a task with its optional external tool session.</summary>
    /// <param name="task">The user's question and available tools.</param>
    /// <param name="token">Cancels model requests and pending tool calls.</param>
    /// <param name="externalTools">The connected session for the task's external tools.</param>
    public Task<RunResult> RunAsync(AgentTask task, CancellationToken token, IExternalTools? externalTools) =>
        RunAsync(task, token, externalTools, null);

    /// <summary>Runs a task with its connected tools and optional user clarification channel.</summary>
    /// <param name="task">The user's question and available tools.</param>
    /// <param name="token">Cancels model, tool and user exchanges.</param>
    /// <param name="externalTools">The connected session for the task's external tools.</param>
    /// <param name="clarification">The channel for a user reply when a question blocks progress.</param>
    public Task<RunResult> RunAsync(AgentTask task, CancellationToken token, IExternalTools? externalTools,
        IUserClarification? clarification) => AgentTelemetry.MeasureAsync(AgentTelemetry.RESEARCH,
            () => RunCoreAsync(task, token, externalTools, clarification));

    private async Task<RunResult> RunCoreAsync(AgentTask task, CancellationToken token, IExternalTools? externalTools,
        IUserClarification? clarification)
    {
        ArgumentNullException.ThrowIfNull(task);
        token.ThrowIfCancellationRequested();
        var requested = task.Mode ?? (_useWorkflow ? ResearchMode.Workflow :
            _reviewer is null || task.IsChat ? ResearchMode.Single : ResearchMode.Team);
        var (mode, reason) = ResearchRouter.Choose(task, requested, _maxTurns, _reviewer is not null);
        bool review = mode == ResearchMode.Team;
        if (review && (_maxTurns < ReviewAgent.MIN_TURNS || _reviewer is null || _journal is not null))
        {
            throw new InvalidOperationException("Team mode needs a reviewer, two turns and no checkpoint.");
        }
        if (task.Mode.HasValue || mode != ResearchMode.Single)
        {
            _observer.RouteSelected(mode, reason);
        }
        System.Diagnostics.Activity.Current?.SetTag("agent.mode", mode.ToString());
        if (mode == ResearchMode.Single)
        {
            task = task.WithDirectReport();
        }
        int workerTurns = review ? _maxTurns - 1 : _maxTurns;
        if (_journal is not null)
        {
            await _journal.OpenAsync(task, token);
        }
        await using var run = new RunContext(task, _client, _observer, _tools, externalTools, clarification,
            workerTurns, _maxTokens, _maxExternalTools, _policies, _journal);
        try
        {
            var draft = mode == ResearchMode.Workflow
                ? await ResearchWorkflow.ExecuteAsync(task, run, _maxTurns,
                    cancellation => RunHarnessAsync(run, clarification, cancellation), token)
                : await RunHarnessAsync(run, clarification, token);
            bool directReport = mode == ResearchMode.Single && !task.HostValidatesEvidence && !task.ExtractFacts
                && !task.AnswerOnly && RequestedResult.IsRequested(task.Question);
            if (CheckDraft(task, directReport, ref draft) is { } initialIssue)
            {
                (string Code, string Message)? rejection = initialIssue;
                if (!run.Repairing && draft.Turns < workerTurns && run.CanReview)
                {
                    run.RepairEvidence(initialIssue.Code);
                    draft = await RunHarnessAsync(run, clarification, token);
                    rejection = CheckDraft(task, directReport, ref draft);
                }
                if (rejection is { } issue)
                {
                    throw Rejected(issue, draft);
                }
            }
            var completed = review
                ? await ReviewWorkflow.ExecuteAsync(task, run, _reviewer!, draft,
                    cancellation => RunHarnessAsync(run, clarification, cancellation), token)
                : draft;
            if (review && ReportEvidence.Issue(task, completed) is { } reviewedIssue)
            {
                throw Rejected(reviewedIssue, completed);
            }
            _logger.LogDebug("Run completed after {TurnCount} model turns", completed.Turns);
            return completed;
        }
        catch (Exception error)
        {
            error.Data[typeof(RunUsage)] = run.Usage;
            throw;
        }
    }

    private static (string Code, string Message)? CheckDraft(AgentTask task, bool directReport, ref RunResult draft)
    {
        if (directReport)
        {
            List<string> verified = [];
            if (RequestedLines.Supported(task, draft, verified, unique: true, unordered: true))
            {
                draft = draft.WithOrderedRecords(task.Question, verified).WithComparison(task.Question, verified);
            }
        }
        var issue = ReportEvidence.Issue(task, draft);
        if (issue is null || !directReport)
        {
            return issue;
        }
        var restored = draft.WithRecordReport(task);
        if (ReferenceEquals(restored, draft) || ReportEvidence.Issue(task, restored) is not null)
        {
            return issue;
        }
        draft = restored;
        return null;
    }

    private static InvalidDataException Rejected((string Code, string Message) issue, RunResult draft)
    {
        var error = new InvalidDataException(issue.Message);
        error.Data[typeof(EvidenceRejection)] = new EvidenceRejection(issue.Code, draft.Turns, draft.Tokens);
        return error;
    }

    private async Task<RunResult> RunHarnessAsync(RunContext run, IUserClarification? clarification,
        CancellationToken token)
    {
        var chat = new RunChatClient(run);
        var agent = CreateHarness(chat, run.TurnLimit);
        using var telemetry = agent.GetService<OpenTelemetryAgent>();
        using var pipeline = agent.GetService<IChatClient>()
            ?? throw new InvalidOperationException("The agent harness requires a chat client.");
        var session = await agent.CreateSessionAsync(token);
        if (_skillDirectory is not null && !run.HasSkill)
        {
            run.ActivateSkill(await _skills.LoadAsync(_skillDirectory, agent, session, token));
        }
        var response = await agent.RunAsync(run.Question, session, cancellationToken: token);
        while (response.Messages.SelectMany(message => message.Contents)
            .OfType<ToolApprovalRequestContent>().ToArray() is { Length: > 0 } requests)
        {
            var decisions = new ChatMessage(ChatRole.User, new List<AIContent>());
            foreach (var request in requests)
            {
                decisions.Contents.Add(await chat.DecideAsync(request, clarification as IToolApproval, token));
            }

            response = await agent.RunAsync([decisions], session, cancellationToken: token);
        }
        return response.Messages.LastOrDefault()?.RawRepresentation as RunResult
            ?? throw new InvalidDataException("Expected a completed run from the agent.");
    }

    internal static HarnessAgent CreateHarness(RunChatClient chat, int maxTurns)
    {
        var options = new HarnessAgentOptions
        {
            Name = AGENT_NAME,
            OpenTelemetrySourceName = AGENT_NAME,
            MaximumIterationsPerRequest = maxTurns,
            // Instructions and tools come exclusively from the task's provider contract.
            HarnessInstructions = string.Empty,
            DisableWebSearch = true,
            DisableFileMemory = true,
            DisableAgentSkillsProvider = true,
            DisableTodoProvider = true,
            DisableAgentModeProvider = true,
            DisableToolAutoApproval = true
        };
        ConfigureRecovery(options, maxTurns);
        var agent = new HarnessAgent(chat, options);
        var functions = agent.GetService<FunctionInvokingChatClient>()
            ?? throw new InvalidOperationException("The agent harness requires function invocation.");
        functions.AdditionalTools = chat.Functions;
        functions.FunctionInvoker = chat.Middleware.InvokeAsync;
        functions.AllowConcurrentInvocation = false;
        functions.MaximumConsecutiveErrorsPerRequest = 0;
        return agent;
    }

    private static void ConfigureRecovery(HarnessAgentOptions options, int maxTurns)
    {
        // Only the loop evaluator API is experimental in Harness 1.28. Keep the opt-in local to this adapter.
#pragma warning disable MAAI001
        options.LoopAgentOptions = new LoopAgentOptions
        {
            MaxIterations = maxTurns,
            NonStreamingReturnsLastResponseOnly = true
        };
        options.LoopEvaluators = [new DelegateLoopEvaluator(static (context, token) =>
        {
            token.ThrowIfCancellationRequested();
            var last = context.LastResponse.Messages.LastOrDefault()?.RawRepresentation;
            if (last is ToolContinuation)
            {
                AgentTelemetry.RecordRecovery();
            }
            return ValueTask.FromResult(last is ToolContinuation ? LoopEvaluation.Continue() : LoopEvaluation.Stop());
        })];
#pragma warning restore MAAI001
    }

    private const string AGENT_NAME = "SimpleAgent";
    private readonly IModelClient _client;
    private readonly ILocalTools _tools;
    private readonly IRunObserver _observer;
    private readonly IReviewAgent? _reviewer;
    private readonly bool _useWorkflow;
    private readonly ISkillLoader _skills;
    private readonly string? _skillDirectory;
    private readonly int _maxTurns;
    private readonly long? _maxTokens;
    private readonly AgentPolicies _policies;
    private readonly IRunJournal? _journal;
    private readonly int? _maxExternalTools;
    private readonly ILogger<AgentRunner> _logger;
}
