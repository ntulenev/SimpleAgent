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
        _console = console;
    }

    internal void Begin(Command command, AgentTask task, string model)
    {
        _clock.Restart();
        _waiting = command.Demo ? "Reading replay…" : "Waiting for OpenAI…";
        string modelLabel = command.Demo ? "bundled model events" : model;
        string mode = command.Demo ? "OFFLINE REPLAY" : "LIVE";
        _console.Write(new Rule("[bold aqua]SIMPLE AGENT[/] [grey] /  RUN INSPECTOR[/]")
            .RuleStyle("grey").LeftJustified());
        _console.MarkupLine($"[bold]{mode}[/]  [grey]·[/]  {Escape(modelLabel)}");
        _console.Write(new Panel(new Text(Clean(command.Question)))
            .Header(" Task ").RoundedBorder().BorderColor(Color.Teal).Expand());
        _console.MarkupLine("[grey]ELAPSED     EXECUTION TRACE[/]");
        if (task.Attachment?.Pdf is { } pdf)
        {
            Detail("Attachment", $"{task.Attachment.Name} · {pdf.PageCount} PDF page(s) · local text extraction");
        }

        if (task.Attachment?.Image is { } image)
        {
            Detail("Attachment", $"{task.Attachment.Name} · preview {image.Width} × {image.Height} px");
        }

        if (task.Attachment is { Sheets.IsEmpty: false } workbook)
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
        Stage(call.Name, $"local tool · {call.Id.Value}");
        Detail("Arguments", call.Arguments);
        _status?.Status(Escape(call.Name));
        _stage.Restart();
    }

    /// <inheritdoc/>
    public void ToolFinished(ToolExecution result)
    {
        if (result.TableSummary is not null)
        {
            Detail("Table", result.TableSummary);
        }

        Detail(result.Error is null ? "Result" : "Tool error", result.Error ?? result.Output);
        Detail("Returned", $"{_stage.Elapsed.TotalMilliseconds:0.###} ms");
    }

    private void Stage(string name, string detail)
    {
        _console.MarkupLine($"[grey]{_clock.Elapsed.TotalSeconds,7:0.000}s[/]  [aqua]◆[/] " +
            $"[bold]{Escape(name)}[/]  [grey]{Escape(detail)}[/]");
    }

    /// <inheritdoc/>
    public void Detail(string name, string detail)
    {
        _console.MarkupLine($"[grey]{_clock.Elapsed.TotalSeconds,7:0.000}s  │[/]   " +
            $"[teal]{Escape(name)}[/]  {Escape(Preview(detail))}");
    }

    internal void Finish(RunResult result)
    {
        _console.WriteLine();
        _console.Write(new Panel(new Text(Clean(result.Answer)))
            .Header("[bold green] Model answer [/]").RoundedBorder().BorderColor(Color.Green).Expand());
        var calculations = result.Executions.Where(item => item.Call.Name == ToolNames.CALCULATOR)
            .Select(item => item.Calculation?.Equation ?? $"Failed · {item.Error}");
        foreach (string calculation in calculations.DefaultIfEmpty("Not called"))
        {
            _console.MarkupLine($"[teal]Calculator[/]  {Escape(calculation)}");
        }

        foreach (var source in result.Sources)
        {
            _console.MarkupLine($"[teal]Source[/]  {Escape(source.Title)}  {Escape(source.Url)}");
        }

        int turns = result.Turns;
        int functions = result.Executions.Length;
        string usage = result.Tokens?.ToString("N0", CultureInfo.InvariantCulture) ?? "unreported";
        string turnLabel = turns == 1 ? "model turn" : "model turns";
        string callLabel = functions == 1 ? "local call" : "local calls";
        _console.MarkupLine($"[green]✓ Completed[/]  ·  {turns} {turnLabel}  ·  {functions} {callLabel}" +
            $"  ·  {usage} tokens  ·  {_clock.Elapsed.TotalSeconds:0.00}s");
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

    private const int PREVIEW_WIDTH = 180;
    private const char LINE_FEED = '\n';
    private readonly IAnsiConsole _console;
    private string _waiting = string.Empty;
    private StatusContext? _status;
    private readonly Stopwatch _stage = new();
    private readonly Stopwatch _clock = new();
}
