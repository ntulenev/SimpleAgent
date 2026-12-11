using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Logic;

/// <summary>Coordinates model turns and local tools until the task yields a final answer.</summary>
public sealed class AgentRunner
{
    /// <summary>Connects the run policy to the session's model, tools and progress observer.</summary>
    /// <param name="client">The model provider.</param>
    /// <param name="tools">The local function dispatcher.</param>
    /// <param name="observer">The session's lifecycle observer.</param>
    /// <param name="options">The validated turn budget.</param>
    /// <param name="logger">The run diagnostics logger.</param>
    public AgentRunner(IModelClient client, ILocalTools tools, IRunObserver observer, IOptions<RunOptions> options,
        ILogger<AgentRunner> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentNullException.ThrowIfNull(options);
        if (!options.Value.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Invalid model turn budget.");
        }

        _client = client;
        _tools = tools;
        _observer = observer;
        _maxTurns = options.Value.MaxTurns;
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
    public async Task<RunResult> RunAsync(AgentTask task, CancellationToken token, IExternalTools? externalTools,
        IUserClarification? clarification)
    {
        ArgumentNullException.ThrowIfNull(task);
        var allowance = new AttachmentAllowance(task.Tools.Contains(ToolNames.OPEN_DOCUMENT));
        await using var webSession = allowance.WebDocumentsEnabled ? _tools.StartWebSession() : null;
        List<ToolContinuation> history = [];
        HashSet<string> unresolved = new(StringComparer.OrdinalIgnoreCase);
        bool retriedSearch = false;
        for (int turn = 1; turn <= _maxTurns; turn++)
        {
            token.ThrowIfCancellationRequested();
            _observer.ModelStarted(turn);
            var availableTask = task.WithUserClarification(clarification is not null && turn < _maxTurns);
            var turnTask = allowance.PrepareTurn(availableTask).WithRemainingTurns(_maxTurns - turn + 1);
            var response = await _client.SendAsync(turnTask, history.LastOrDefault(), token);
            _observer.ModelFinished(response);
            if (response.Calls.IsEmpty)
            {
                if (!retriedSearch && response.AllSearchesFailed && string.IsNullOrWhiteSpace(response.Answer)
                    && turnTask.Tools.Contains(ToolNames.WEB) && turn + 1 < _maxTurns)
                {
                    history.Add(ToolContinuation.RetrySearch(response));
                    retriedSearch = true;
                    continue;
                }

                if (unresolved.Count != 0)
                {
                    throw new InvalidDataException("Unresolved task checkpoints: " + string.Join(", ", unresolved));
                }

                if (string.IsNullOrWhiteSpace(response.Answer))
                {
                    throw new InvalidDataException("Web search failed and the model returned no answer.");
                }

                _logger.LogDebug("Run completed after {TurnCount} model turns", turn);
                return new RunResult(response, history);
            }

            if (turnTask.IsFinalTurn)
            {
                break;
            }

            List<ToolExecution> outputs = [];
            var nextTask = task;
            foreach (var call in response.Calls)
            {
                token.ThrowIfCancellationRequested();
                _observer.ToolStarted(call);
                ToolExecution execution;
                if (call.Name == ToolNames.ASK_USER)
                {
                    execution = clarification is null
                        ? ToolExecution.Failed(call, "User clarification is unavailable for this task.")
                        : await clarification.AskAsync(call, token);
                    clarification = null;
                }
                else
                {
                    execution = task.ExternalTools.ContainsKey(call.Name) && externalTools is not null
                        ? await externalTools.ExecuteAsync(call, token)
                        : await _tools.ExecuteAsync(call, task.Attachment, allowance, token, webSession);
                }

                if (execution.FileNumber is { } number)
                {
                    if (task.Files.Length > 1 && number > 0 && number <= task.Files.Length)
                    {
                        nextTask = task.SelectFile(number);
                    }
                    else
                    {
                        execution = ToolExecution.Failed(call, "Choose an attachment number offered for this message.");
                    }
                }

                var result = allowance.Admit(execution);
                _observer.ToolFinished(result);
                if (result.Checkpoint is { } check)
                {
                    if (check.Verified)
                    {
                        unresolved.Remove(check.Requirement);
                    }
                    else
                    {
                        unresolved.Add(check.Requirement);
                    }

                    _observer.CheckpointObserved(check, _maxTurns - turn);
                }

                outputs.Add(result);
            }

            history.Add(new ToolContinuation(response, outputs));
            task = nextTask;
        }

        throw new TurnLimitExceededException(_maxTurns);
    }

    private readonly IModelClient _client;
    private readonly ILocalTools _tools;
    private readonly IRunObserver _observer;
    private readonly int _maxTurns;
    private readonly ILogger<AgentRunner> _logger;
}
