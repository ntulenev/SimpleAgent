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
internal sealed class RunTrace : IRunObserver, IResponseProgress
{
    /// <summary>Connects the run timeline to the selected terminal.</summary>
    /// <param name="console">The terminal used for timeline and answer rendering.</param>
    public RunTrace(IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(console);
        _console = console;
        _display = new TraceDisplay(console);
    }

    internal void Begin(Command command, AgentTask task, string model)
    {
        _clock.Restart();
        _waiting = command.Demo ? "Reading replay…" : "Waiting for OpenAI…";
        string modelLabel = command.Demo ? "bundled model events" : model;
        _mode = command.Demo ? TraceMode.Demo : TraceMode.Live;
        _recording = command.Recording is { } output ? new TraceRecording(output) : null;
        Emit(TraceKind.Start, modelLabel, command.Question);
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

    internal async Task<T> WaitAsync<T>(Func<Task<T>> work)
    {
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
    public void ModelStarted(int turn)
    {
        Stage($"Model turn {turn}", turn == 1 ? "submit task" : "return tool outputs");
        _status?.Status(Escape(_waiting));
        _stage.Restart();
    }

    /// <inheritdoc/>
    public void ModelFinished(ModelTurn response) =>
        Detail("Received", $"{response.Id.Value} · {_stage.Elapsed.TotalMilliseconds:N0} ms");

    /// <inheritdoc/>
    public void ToolStarted(FunctionCall call)
    {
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
        if (result.Resolution is { } resolution)
        {
            foreach (var (label, value) in resolution.Rows)
            {
                Emit(TraceKind.Detail, label, value);
            }
        }

        if (result.TableSummary is not null)
        {
            Detail(result.Call.Name == ToolNames.TABLE_JOIN ? "Join" : "Table", result.TableSummary);
        }

        if (result.Query is { } query && result.QueryResult is { } rows)
        {
            for (int index = 0; index < query.Sources.Length; index++)
            {
                Emit(TraceKind.Detail, $"Input t{index + 1}", query.Sources[index].Origin);
            }

            Emit(TraceKind.Detail, "SQL", query.Sql);
            Emit(TraceKind.Detail, "Columns", string.Join(" | ", rows.Columns));
            foreach (var row in rows.Rows)
            {
                Emit(TraceKind.Detail, "Row", string.Join(" | ", row.Select(cell => cell ?? "NULL")));
            }

            Detail("Rows", $"{rows.Rows.Length} returned" + (rows.Truncated ? " · more rows available" : string.Empty));
        }
        else if ((result.EntityPath?.Rows ?? result.Entity?.Rows) is { } entityRows)
        {
            foreach (var (label, value) in entityRows)
            {
                Emit(TraceKind.Detail, label, value);
            }
        }
        else if (result.Search is { } search)
        {
            Detail("Matches", search.Summary);
            foreach (var hit in search.Hits)
            {
                Emit(TraceKind.Detail, "Source", hit.Citation);
                Emit(TraceKind.Detail, "Quote", hit.Quote);
            }
        }
        else if (result.Conversion is { } conversion)
        {
            foreach (string rule in conversion.Rules)
            {
                Detail("Unit rule", rule);
            }

            Detail("Converted", conversion.Equation);
        }
        else if (result.Time is { } time)
        {
            foreach (var (label, value) in time.Evidence)
            {
                Detail(label, value);
            }
        }
        else if (result.ListedArrays is { } index)
        {
            foreach (var sheet in index.Arrays)
            {
                int count = sheet.Rows - 1;
                Detail("Array", $"{sheet.Name} · {count} {(count == 1 ? "record" : "records")}");
                var names = Enumerable.Range(1, sheet.Columns).Select(column => sheet.At(1, column));
                Detail("Fields", string.Join(" | ", names));
            }
        }
        else if (result.Comparison is { } comparison)
        {
            Detail("Join", $"{comparison.Matched} matched · {comparison.LeftOnly} left only · " +
                $"{comparison.RightOnly} right only · {comparison.Undefined} undefined");
            int rank = 0;
            foreach (var row in comparison.Rows)
            {
                string unit = comparison.Percentage ? "%" : string.Empty;
                string cells = FormattableString.Invariant(
                    $"{row.LeftCell} = {row.Before:G29} → {row.RightCell} = {row.After:G29}");
                string evidence = FormattableString.Invariant($"{row.Key} · {cells} · change {row.Change:G6}{unit}");
                Detail($"Rank {++rank}", evidence);
            }
        }
        else if (result.Capture is { } capture)
        {
            Detail("Snapshot", capture.Captured.ToString("u", CultureInfo.InvariantCulture));
            foreach (string line in capture.Page.Text.Split(LINE_FEED, StringSplitOptions.RemoveEmptyEntries))
            {
                Detail("Evidence", line);
            }
        }
        else if (result.OpenedMember is not null)
        {
            Detail("Opened", result.Output);
        }
        else if (result.Call.Name == ToolNames.ARCHIVE_LIST && result.Error is null)
        {
            foreach (string entry in result.Output.Split(LINE_FEED))
            {
                Detail("ZIP entry", entry);
            }
        }
        else if (result.Call.Name == ToolNames.INTERACT_WEB_PAGE && result.Error is null)
        {
            foreach (string line in result.Output.Split(LINE_FEED, StringSplitOptions.TrimEntries))
            {
                string[] parts = line.Split(" · ", LABEL_AND_VALUE, StringSplitOptions.None);
                Detail(parts.Length > 1 ? parts[0] : "Page", parts[^1]);
            }
        }
        else if (result.Call.Name == ToolNames.OCR_READ && result.Error is null)
        {
            string[] lines = result.Output.Split(LINE_FEED);
            Detail("OCR", lines[0]);
            foreach (string line in lines.Skip(1))
            {
                Detail("Evidence", line);
            }
        }
        else if (result.Call.Name == ToolNames.ASK_USER && result.Error is null)
        {
            Detail("Result", "User reply received");
        }
        else if (result.Resolution is null || result.Error is not null)
        {
            Detail(result.Error is null ? "Result" : "Tool error", result.Error ?? result.Output);
        }

        Detail("Returned", $"{_stage.Elapsed.TotalMilliseconds:0.###} ms");
    }

    /// <inheritdoc/>
    public void CheckpointObserved(TaskCheckpoint checkpoint, int remainingTurns)
    {
        string turns = remainingTurns == 1 ? "model turn" : "model turns";
        Stage("Checkpoint", $"{(checkpoint.Verified ? "Verified" : "Retry")} · {remainingTurns} {turns} left");
        Detail("Requirement", checkpoint.Requirement);
        Detail("Source", checkpoint.Source);
        Detail("Evidence", checkpoint.Evidence);
    }

    private void Stage(string name, string detail) => Emit(TraceKind.Stage, name, detail);

    /// <inheritdoc/>
    public void Detail(string name, string detail) => Emit(TraceKind.Detail, name, Preview(detail));

    internal void Finish(RunResult result)
    {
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

    private void Emit(TraceKind kind, string label, string text)
    {
        var entry = new TraceEntry(kind, _clock.ElapsedMilliseconds, Clean(label), Clean(text));
        _recording?.Append(entry);
        _display.Render(entry, _mode);
    }

    internal static string Clean(string value) =>
        string.Concat(value.Where(c => c == LINE_FEED || (!char.IsControl(c)
            && char.GetUnicodeCategory(c) != UnicodeCategory.Format)));

    private static string Escape(string value) => Markup.Escape(Clean(value));

    private static string Preview(string value)
    {
        string line = Clean(value).Replace(LINE_FEED, ' ').Trim();
        return line.Length <= PREVIEW_WIDTH ? line : line[..PREVIEW_WIDTH] + "…";
    }

    private const int LABEL_AND_VALUE = 2;
    private const int PREVIEW_WIDTH = 180;
    private const char LINE_FEED = '\n';
    private readonly IAnsiConsole _console;
    private readonly TraceDisplay _display;
    private TraceMode _mode;
    private TraceRecording? _recording;
    private string _waiting = string.Empty;
    private StatusContext? _status;
    private readonly Stopwatch _stage = new();
    private readonly Stopwatch _clock = new();
}
