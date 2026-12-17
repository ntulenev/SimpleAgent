using System.Diagnostics;
using System.Globalization;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using SimpleAgent.OpenAI;
using Spectre.Console;

namespace SimpleAgent.Terminal;

/// <summary>Renders the observed run as a scrollable, timestamped terminal timeline.</summary>
internal sealed class RunTrace : IRunTrace
{
    /// <summary>Connects the run timeline to the selected terminal.</summary>
    /// <param name="console">The terminal used for timeline and answer rendering.</param>
    /// <param name="display">The renderer bound to this console.</param>
    public RunTrace(IAnsiConsole console, ITraceRenderer display)
    {
        ArgumentNullException.ThrowIfNull(console);
        ArgumentNullException.ThrowIfNull(display);
        _console = console;
        _display = display;
    }

    /// <inheritdoc/>
    public void Begin(Command command, AgentTask task, string model)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(command);
        _clock.Restart();
        _waiting = command.Demo ? "Reading replay…" : "Waiting for OpenAI…";
        string modelLabel = command.Demo ? "bundled model events" : model;
        _mode = command.Demo ? TraceMode.Demo : TraceMode.Live;
        _recording = command.Recording is { } output ? new TraceRecording(output) : null;
        Emit(TraceKind.Start, modelLabel, command.Question);
        Detail(TraceComparison.PROMPTS, ResponsesClient.PromptRevision);
        if (task.Attachment?.Audio is { } audio)
        {
            Detail("Attachment", $"{task.Attachment.Name} · {audio.Duration.TotalSeconds:0.###} s · voice note");
        }

        if (task.Attachment?.Word is { } word)
        {
            Detail("Attachment", $"{task.Attachment.Name} · DOCX · {word.PassageCount} searchable passages");
        }

        if (task.Attachment?.Ocr is { IsPdf: true } scan)
        {
            Detail("Attachment", $"{task.Attachment.Name} · {scan.PageCount} PDF page(s) · local OCR available");
        }

        if (task.Attachment?.Pdf is { } pdf)
        {
            Detail("Attachment", $"{task.Attachment.Name} · {pdf.PageCount} PDF page(s) · local text extraction");
        }

        if (task.Attachment?.Image is { } image)
        {
            Detail("Attachment", $"{task.Attachment.Name} · preview {image.Width} × {image.Height} px");
        }

        if (task.Attachment?.Json is { } json)
        {
            Detail("Attachment", $"{task.Attachment.Name} · JSON · {json.Arrays.Length} record array(s)");
        }
        else if (task.Attachment is { Sheets.IsEmpty: false } workbook)
        {
            Detail("Attachment", $"{workbook.Name} · {workbook.Sheets.Length} sheet(s)");
        }

        var names = task.Tools.Select(name => name == ToolNames.READ_FILE ? $"{name} ({task.Attachment!.Name})" : name);
        Detail("Available tools", string.Join(" · ", names));
    }

    /// <inheritdoc/>
    public async Task<T> WaitAsync<T>(Func<Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (!_console.Profile.Capabilities.Interactive || !_console.Profile.Capabilities.Ansi)
        {
            return await work();
        }

        return await _console.Status().Spinner(Spinner.Known.Dots)
            .StartAsync(Escape(_waiting), async context =>
            {
                _status = context;
                try
                {
                    return await work();
                }
                finally
                {
                    _status = null;
                }
            });
    }

    /// <inheritdoc/>
    public void RouteSelected(ResearchMode mode, string reason) => Detail("Research mode", $"{mode} · {reason}");

    /// <inheritdoc/>
    public void ModelStarted(int turn)
    {
        Stage($"{TraceComparison.MODEL_PREFIX}{turn}", turn == 1 ? "submit task" : "continue task");
        _status?.Status(Escape(_waiting));
        _stage.Restart();
    }

    /// <inheritdoc/>
    public void ModelFinished(ModelTurn response)
    {
        ArgumentNullException.ThrowIfNull(response);
        Detail("Received", $"{response.Id.Value} · {_stage.Elapsed.TotalMilliseconds:N0} ms");
        if (response.Review is { } review)
        {
            Detail("Review", ReviewSummary.Describe(review));
        }
    }

    /// <inheritdoc/>
    public void ToolStarted(FunctionCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        string kind = call.Name switch
        {
            ToolNames.ASK_USER => "user input",
            ToolNames.TRANSCRIBE_AUDIO => "audio tool",
            ToolNames.ENTITY_LOOKUP or ToolNames.ENTITY_PATH => "Wikidata API",
            _ => "local tool"
        };
        Stage(call.Name, $"{kind} · {call.Id.Value}");
        Detail("Arguments", call.Arguments);
        _status?.Status(Escape(call.Name));
        _stage.Restart();
    }

    /// <inheritdoc/>
    public void ToolFinished(ToolExecution result)
    {
        foreach (var detail in ToolTrace.Details(result))
        {
            Emit(detail);
        }

        Detail("Returned", $"{_stage.Elapsed.TotalMilliseconds:0.###} ms");
    }

    /// <inheritdoc/>
    public void CheckpointObserved(TaskCheckpoint checkpoint, int remainingTurns)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        string turns = remainingTurns == 1 ? "model turn" : "model turns";
        Stage("Checkpoint", $"{(checkpoint.Verified ? "Verified" : "Retry")} · {remainingTurns} {turns} left");
        Detail("Requirement", checkpoint.Requirement);
        Detail("Source", checkpoint.Source);
        Detail("Evidence", checkpoint.Evidence);
    }

    private void Stage(string name, string detail) => Emit(TraceKind.Stage, name, detail);

    /// <inheritdoc/>
    public void Detail(string name, string detail) => Emit(TraceDetail.Preview(name, detail));

    /// <inheritdoc/>
    public void Finish(RunResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        Emit(TraceKind.Answer, string.Empty, result.Answer);
        var calculations = result.Executions.Where(item => item.Call.Name == ToolNames.CALCULATOR)
            .Select(item => item.Calculation?.Equation ?? $"Failed · {item.Error}");
        foreach (string calculation in calculations.DefaultIfEmpty("Not called"))
        {
            Emit(TraceKind.Summary, "Calculator", calculation);
        }

        foreach (var source in result.Sources)
        {
            Emit(TraceKind.Summary, "Source", $"{source.Title}  {source.Url}");
        }

        int turns = result.Turns;
        int functions = result.Executions.Length;
        string usage = result.Tokens?.ToString("N0", CultureInfo.InvariantCulture) ?? "unreported";
        string tokenLabel = result.Executions.Any(item => item.Call.Name == ToolNames.TRANSCRIBE_AUDIO)
            ? "Responses tokens" : "tokens";
        string turnLabel = turns == 1 ? "model turn" : "model turns";
        string callLabel = functions == 1 ? "local call" : "local calls";
        Emit(TraceKind.Completed, string.Empty, $"{turns} {turnLabel}  ·  {functions} {callLabel}" +
            $"  ·  {usage} {tokenLabel}  ·  {_clock.Elapsed.TotalSeconds:0.00}s");
    }

    private void Emit(TraceDetail detail) => Emit(TraceKind.Detail, detail.Label, detail.Text);

    private void Emit(TraceKind kind, string label, string text)
    {
        var entry = new TraceEntry(kind, _clock.ElapsedMilliseconds, Clean(label), Clean(text));
        _recording?.Append(entry);
        _display.Render(entry, _mode);
    }

    internal static string Clean(string value) => InteractionText.Clean(value);

    private static string Escape(string value) => Markup.Escape(Clean(value));

    private readonly IAnsiConsole _console;
    private readonly ITraceRenderer _display;
    private TraceMode _mode;
    private TraceRecording? _recording;
    private string _waiting = string.Empty;
    private StatusContext? _status;
    private readonly Stopwatch _stage = new();
    private readonly Stopwatch _clock = new();
}
