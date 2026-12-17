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
internal sealed class ConsoleSession : ITaskSession
{
    /// <summary>Connects the application use case to the terminal.</summary>
    /// <param name="runner">The model and tool coordinator.</param>
    /// <param name="trace">The current terminal timeline.</param>
    /// <param name="options">The live model configuration.</param>
    /// <param name="store">The optional conversation checkpoint for this command.</param>
    /// <param name="clarification">The terminal input channel when clarification was enabled.</param>
    /// <param name="loader">Selected document handlers.</param>
    public ConsoleSession(IAgentRunner runner, IRunTrace trace, IOptions<OpenAiOptions> options,
        IConversationStore store, IAttachmentLoader loader, IUserClarification? clarification = null)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(trace);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(loader);
        _loader = loader;
        _store = store;
        _runner = runner;
        _trace = trace;
        _model = options.Value.UseCodex ? "ChatGPT (Codex)" : options.Value.Model;
        _clarification = clarification;
    }

    /// <inheritdoc/>
    public async Task<RunResult> RunAsync(Command command, CancellationToken token,
        IExternalTools? externalTools = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        var attachment = command.File is null ? null : await _loader.LoadAsync(command.File, token);
        var task = new AgentTask(command.Question, command.Web, attachment, command.Evaluation is not null,
            command.Report is not null, allowWebDocuments: !command.Demo && command.Checkpoint is null);
        if (externalTools is not null)
        {
            task = task.WithExternalTools(externalTools.Definitions);
        }

        var clarification = command.Clarify ? _clarification : null;
        if (command.SessionName is not null && _store.Load() is { } previous)
        {
            task = task.Resume(previous);
        }
        if (command.Interactive && _previous is not null)
        {
            task = task.Resume(_previous);
        }
        if (command.Auto)
        {
            task = task.WithMode(ResearchMode.Auto);
        }
        _trace.Begin(command, task, _model);
        var result = clarification is null
            ? await _trace.WaitAsync(() => _runner.RunAsync(task, token, externalTools))
            : await _runner.RunAsync(task, token, externalTools, clarification);
        if (command.Report is not null &&
            !result.Executions.Any(execution => execution.Call.Name == ToolNames.WRITE_REPORT
                && execution.Error is null))
        {
            throw new InvalidOperationException("The run ended without exporting the requested report.");
        }

        token.ThrowIfCancellationRequested();
        if (command.SessionName is not null)
        {
            _store.Save(result.FinalResponse);
        }
        if (command.Interactive)
        {
            _previous = result.ResearchResponse;
        }
        _trace.Finish(result);
        return result;
    }

    private SimpleAgent.Models.Turns.ResponseId? _previous;
    private readonly IAgentRunner _runner;
    private readonly IAttachmentLoader _loader;
    private readonly IConversationStore _store;
    private readonly IRunTrace _trace;
    private readonly string _model;
    private readonly IUserClarification? _clarification;
}
