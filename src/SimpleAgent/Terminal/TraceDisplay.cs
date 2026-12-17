using Spectre.Console;

namespace SimpleAgent.Terminal;

/// <summary>Draws the same visible events for live sessions and offline recordings.</summary>
internal sealed class TraceDisplay : ITracePlayback, ITraceRenderer
{
    /// <summary>Connects trace rendering to the selected terminal.</summary>
    /// <param name="console">The configured terminal output.</param>
    public TraceDisplay(IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(console);
        _console = console;
    }

    /// <inheritdoc/>
    public async Task ReplayAsync(string path, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(path);
        var entries = TraceRecording.Read(path);
        long last = 0;
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            if (_console.Profile.Capabilities.Interactive && _console.Profile.Capabilities.Ansi)
            {
                int delay = (int)Math.Min(entry.Milliseconds - last, MAX_PLAYBACK_PAUSE_MS);
                await Task.Delay(delay, token);
            }

            Render(entry, TraceMode.Playback);
            last = entry.Milliseconds;
        }
    }

    /// <inheritdoc/>
    public void Render(TraceEntry entry, TraceMode mode)
    {
        ArgumentNullException.ThrowIfNull(entry);
        string label = Markup.Escape(RunTrace.Clean(entry.Label));
        string text = Markup.Escape(RunTrace.Clean(entry.Text));
        double seconds = entry.Milliseconds / (double)TimeSpan.MillisecondsPerSecond;
        switch (entry.Kind)
        {
            case TraceKind.Start:
                string banner = mode == TraceMode.Live ? "LIVE" : "OFFLINE REPLAY";
                _console.Write(new Rule("[bold aqua]SIMPLE AGENT[/] [grey] /  RUN INSPECTOR[/]")
                    .RuleStyle("grey").LeftJustified());
                _console.MarkupLine($"[bold]{banner}[/]  [grey]·[/]  {label}");
                _console.Write(new Panel(new Text(RunTrace.Clean(entry.Text)))
                    .Header(" Task ").RoundedBorder().BorderColor(Color.Teal).Expand());
                _console.MarkupLine("[grey]ELAPSED     EXECUTION TRACE[/]");
                break;
            case TraceKind.Stage:
                _console.MarkupLine($"[grey]{seconds,7:0.000}s[/]  [aqua]◆[/] [bold]{label}[/]  [grey]{text}[/]");
                break;
            case TraceKind.Detail:
                _console.MarkupLine($"[grey]{seconds,7:0.000}s  │[/]   [teal]{label}[/]  {text}");
                break;
            case TraceKind.Answer:
                _console.WriteLine();
                _console.Write(new Panel(new Text(RunTrace.Clean(entry.Text)))
                    .Header("[bold green] Model answer [/]").RoundedBorder().BorderColor(Color.Green).Expand());
                break;
            case TraceKind.Summary:
                _console.MarkupLine($"[teal]{label}[/]  {text}");
                break;
            case TraceKind.Completed:
                string status = mode == TraceMode.Playback ? "✓ Replayed (recorded totals)" : "✓ Completed";
                _console.MarkupLine($"[green]{status}[/]  ·  {text}");
                break;
        }
    }

    private const int MAX_PLAYBACK_PAUSE_MS = 300;
    private readonly IAnsiConsole _console;
}
