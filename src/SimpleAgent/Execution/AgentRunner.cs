using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;
using SimpleAgent.OpenAI;
using SimpleAgent.Terminal;
using SimpleAgent.Tools;

namespace SimpleAgent.Execution;

/// <summary>Continues model turns until an answer, cancellation, failure or turn limit.</summary>
internal sealed class AgentRunner
{
    /// <summary>Connects the model transport, terminal trace and validated run settings.</summary>
    /// <param name="client">The transport used for every model turn.</param>
    /// <param name="trace">The current session's terminal renderer.</param>
    /// <param name="options">The validated model and run limits.</param>
    /// <param name="logger">The application logger for run diagnostics.</param>
    public AgentRunner(ResponsesClient client, RunTrace trace, IOptions<AgentOptions> options,
        ILogger<AgentRunner> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
        _client = client;
        _trace = trace;
        _options = options.Value;
    }

    internal async Task RunAsync(Command command, CancellationToken token)
    {
        var attachment = command.File is null ? null : await Attachment.LoadAsync(command.File, token);
        var toolbox = new Toolbox(attachment, command.Web);
        _trace.Begin(command, command.Demo ? "bundled model events" : _options.Model);
        string toolNames = command.Web ? "web_search · calculator" : "calculator";
        _trace.Detail("Available tools",
            attachment is null ? toolNames : $"{toolNames} · read_file ({attachment.Name})");
        object input = command.Question;
        string? previous = null;
        int localCalls = 0;
        List<string> calculations = [];
        int? tokens = 0;
        var sources = new HashSet<string>(StringComparer.Ordinal);
        for (int turn = 1; turn <= _options.MaxTurns; turn++)
        {
            token.ThrowIfCancellationRequested();
            _trace.Stage($"Model turn {turn}", previous is null ? "submit task" : "return tool outputs");
            long started = Stopwatch.GetTimestamp();
            var response = await _trace.WaitAsync(command.Demo ? "Reading replay…" : "Waiting for OpenAI…",
                () => _client.SendAsync(input, previous, toolbox.Definitions, token));
            _trace.Detail("Received", $"{response.Id} · {Stopwatch.GetElapsedTime(started).TotalMilliseconds:N0} ms");
            tokens += response.Tokens;
            sources.UnionWith(response.Sources);
            if (response.Calls.Count == 0)
            {
                if (string.IsNullOrWhiteSpace(response.Answer))
                {
                    throw new InvalidDataException("The response contained no answer or local tool call.");
                }

                _trace.Finish(response.Answer, calculations, sources, turn, localCalls, tokens);
                _logger.LogDebug("Run completed after {TurnCount} model turns", turn);
                return;
            }

            if (turn == _options.MaxTurns)
            {
                break;
            }

            List<object> outputs = [];
            foreach (var call in response.Calls)
            {
                token.ThrowIfCancellationRequested();
                localCalls++;
                outputs.Add(Execute(toolbox, call, calculations));
            }

            previous = response.Id;
            input = outputs;
        }

        throw new InvalidOperationException($"Model turn limit reached ({_options.MaxTurns}) before a final answer.");
    }

    private object Execute(Toolbox toolbox, FunctionCall call, List<string> calculations)
    {
        _trace.Stage(call.Name, $"local tool · {call.Id}");
        _trace.Detail("Arguments", call.Arguments);
        string output;
        long started = Stopwatch.GetTimestamp();
        try
        {
            (output, string? calculation) = toolbox.Execute(call.Name, call.Arguments);
            if (calculation is not null)
            {
                calculations.Add(calculation);
            }

            _trace.Detail("Result", output);
        }
        catch (Exception ex) when (ex is ArithmeticException or FormatException or JsonException
            or KeyNotFoundException or InvalidOperationException)
        {
            output = $"Tool error: {ex.Message}";
            if (call.Name == Toolbox.CALCULATOR)
            {
                calculations.Add($"Failed · {ex.Message}");
            }

            _trace.Detail("Tool error", ex.Message);
        }

        _trace.Detail("Returned", $"{Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.###} ms");
        return new { type = "function_call_output", call_id = call.Id, output };
    }

    private readonly ILogger<AgentRunner> _logger;
    private readonly ResponsesClient _client;
    private readonly RunTrace _trace;
    private readonly AgentOptions _options;
}
