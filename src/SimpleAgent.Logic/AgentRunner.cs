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
    public async Task<RunResult> RunAsync(AgentTask task, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(task);
        ToolContinuation? continuation = null;
        List<ToolExecution> executions = [];
        var sources = new HashSet<SourceCitation>();
        long? tokens = 0;
        for (int turn = 1; turn <= _maxTurns; turn++)
        {
            token.ThrowIfCancellationRequested();
            _observer.ModelStarted(turn);
            var response = await _client.SendAsync(task, continuation, token);
            _observer.ModelFinished(response);
            tokens += response.Tokens;
            sources.UnionWith(response.Sources);
            if (response.Calls.IsEmpty)
            {
                _logger.LogDebug("Run completed after {TurnCount} model turns", turn);
                return new RunResult(response, turn, executions, sources, tokens);
            }

            if (turn == _maxTurns)
            {
                break;
            }

            List<ToolExecution> outputs = [];
            foreach (var call in response.Calls)
            {
                token.ThrowIfCancellationRequested();
                _observer.ToolStarted(call);
                var result = _tools.Execute(call, task.Attachment);
                _observer.ToolFinished(result);
                outputs.Add(result);
            }

            continuation = new ToolContinuation(response, outputs);
            executions.AddRange(outputs);
        }

        throw new InvalidOperationException($"Model turn limit reached ({_maxTurns}) before a final answer.");
    }

    private readonly IModelClient _client;
    private readonly ILocalTools _tools;
    private readonly IRunObserver _observer;
    private readonly int _maxTurns;
    private readonly ILogger<AgentRunner> _logger;
}
