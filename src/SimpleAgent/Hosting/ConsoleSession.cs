using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Logic;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.OpenAI;
using SimpleAgent.Terminal;
using SimpleAgent.Tools;

namespace SimpleAgent.Hosting;

/// <summary>Translates a CLI invocation into a task and renders its progress and answer.</summary>
internal sealed class ConsoleSession
{
    /// <summary>Connects the application use case to the terminal.</summary>
    /// <param name="runner">The model and tool coordinator.</param>
    /// <param name="trace">The current terminal timeline.</param>
    /// <param name="options">The live model configuration.</param>
    /// <param name="clarification">The terminal input channel when clarification was enabled.</param>
    public ConsoleSession(AgentRunner runner, RunTrace trace, IOptions<OpenAiOptions> options,
        IUserClarification? clarification = null)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(trace);
        ArgumentNullException.ThrowIfNull(options);
        _runner = runner;
        _trace = trace;
        _model = options.Value.Model;
        _clarification = clarification;
    }

    internal async Task<RunResult> RunAsync(Command command, CancellationToken token,
        IExternalTools? externalTools = null)
    {
        var attachment = command.File is null ? null : await AttachmentReader.LoadAsync(command.File, token);
        var task = new AgentTask(command.Question, command.Web, attachment, command.Evaluation is not null,
            command.Report is not null, allowWebDocuments: !command.Demo);
        if (externalTools is not null)
        {
            task = task.WithExternalTools(externalTools.Definitions);
        }

        var clarification = command.Clarify ? _clarification : null;
        _trace.Begin(command, task, _model);
        var result = clarification is null
            ? await _trace.WaitAsync(() => _runner.RunAsync(task, token, externalTools))
            : await _runner.RunAsync(task, token, externalTools, clarification);
        if (command.Report is not null &&
            !result.Executions.Any(execution => execution.Call.Name == ToolNames.WRITE_REPORT && execution.Error is null))
        {
            throw new InvalidOperationException("The run ended without exporting the requested report.");
        }

        _trace.Finish(result);
        return result;
    }

    private readonly AgentRunner _runner;
    private readonly RunTrace _trace;
    private readonly string _model;
    private readonly IUserClarification? _clarification;
}
