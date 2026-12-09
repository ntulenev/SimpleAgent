using System.Diagnostics;
using System.Globalization;
using SimpleAgent.Hosting;
using Spectre.Console;

namespace SimpleAgent.Terminal;

/// <summary>Renders the observed run as a scrollable, timestamped terminal timeline.</summary>
internal sealed class RunTrace
{
    /// <summary>Connects the run timeline to the selected terminal.</summary>
    /// <param name="console">The terminal used for timeline and answer rendering.</param>
    public RunTrace(IAnsiConsole console)
    {
        _console = console;
    }

    internal void Begin(Command command, string model)
    {
        _clock.Restart();
        string mode = command.Demo ? "OFFLINE REPLAY" : "LIVE";
        _console.Write(new Rule("[bold aqua]SIMPLE AGENT[/] [grey] /  RUN INSPECTOR[/]")
            .RuleStyle("grey").LeftJustified());
        _console.MarkupLine($"[bold]{mode}[/]  [grey]·[/]  {Escape(model)}");
        _console.Write(new Panel(new Text(Clean(command.Question)))
            .Header(" Task ").RoundedBorder().BorderColor(Color.Teal).Expand());
        _console.MarkupLine("[grey]ELAPSED     EXECUTION TRACE[/]");
    }

    internal async Task<T> WaitAsync<T>(string label, Func<Task<T>> work)
    {
        if (!_console.Profile.Capabilities.Interactive || !_console.Profile.Capabilities.Ansi)
        {
            return await work();
        }

        return await _console.Status().Spinner(Spinner.Known.Dots)
            .StartAsync(Escape(label), _ => work());
    }

    internal void Stage(string name, string detail)
    {
        _console.MarkupLine($"[grey]{_clock.Elapsed.TotalSeconds,7:0.000}s[/]  [aqua]◆[/] " +
            $"[bold]{Escape(name)}[/]  [grey]{Escape(detail)}[/]");
    }

    internal void Detail(string name, string detail)
    {
        _console.MarkupLine($"[grey]{_clock.Elapsed.TotalSeconds,7:0.000}s  │[/]   " +
            $"[teal]{Escape(name)}[/]  {Escape(Preview(detail))}");
    }

    internal void Finish(string answer, IReadOnlyList<string> calculations, IEnumerable<string> sources,
        int turns, int functions, int? tokens)
    {
        _console.WriteLine();
        _console.Write(new Panel(new Text(Clean(answer)))
            .Header("[bold green] Model answer [/]").RoundedBorder().BorderColor(Color.Green).Expand());
        foreach (string calculation in calculations.DefaultIfEmpty("Not called"))
        {
            _console.MarkupLine($"[teal]Calculator[/]  {Escape(calculation)}");
        }

        foreach (string source in sources)
        {
            _console.MarkupLine($"[teal]Source[/]  {Escape(source)}");
        }

        string usage = tokens?.ToString("N0", CultureInfo.InvariantCulture) ?? "unreported";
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
    private readonly Stopwatch _clock = new();
}
