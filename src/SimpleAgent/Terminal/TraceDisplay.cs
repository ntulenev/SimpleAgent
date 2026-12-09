using Spectre.Console;

namespace SimpleAgent.Terminal;

/// <summary>Draws the same visible events for live sessions and offline recordings.</summary>
/// <param name="console">The selected console output.</param>
internal sealed class TraceDisplay(IAnsiConsole console)
{
    internal async Task ReplayAsync(string path, CancellationToken token)
    {
        var entries = TraceRecording.Read(path);
        long last = 0;
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            if (console.Profile.Capabilities.Interactive && console.Profile.Capabilities.Ansi)
            {
                int delay = (int)Math.Min(entry.Milliseconds - last, MAX_PLAYBACK_PAUSE_MS);
                await Task.Delay(delay, token);
            }

            Render(entry, TraceMode.Playback);
            last = entry.Milliseconds;
        }
    }

    internal void Render(TraceEntry entry, TraceMode mode)
    {
        string label = Markup.Escape(RunTrace.Clean(entry.Label));
        string text = Markup.Escape(RunTrace.Clean(entry.Text));
        double seconds = entry.Milliseconds / (double)TimeSpan.MillisecondsPerSecond;
        switch (entry.Kind)
        {
            case TraceKind.Start:
                string banner = mode == TraceMode.Live ? "LIVE" : "OFFLINE REPLAY";
                console.Write(new Rule("[bold aqua]SIMPLE AGENT[/] [grey] /  RUN INSPECTOR[/]")
                    .RuleStyle("grey").LeftJustified());
                console.MarkupLine($"[bold]{banner}[/]  [grey]·[/]  {label}");
                console.Write(new Panel(new Text(RunTrace.Clean(entry.Text)))
                    .Header(" Task ").RoundedBorder().BorderColor(Color.Teal).Expand());
                console.MarkupLine("[grey]ELAPSED     EXECUTION TRACE[/]");
                break;
            case TraceKind.Stage:
                console.MarkupLine($"[grey]{seconds,7:0.000}s[/]  [aqua]◆[/] [bold]{label}[/]  [grey]{text}[/]");
                break;
            case TraceKind.Detail:
                console.MarkupLine($"[grey]{seconds,7:0.000}s  │[/]   [teal]{label}[/]  {text}");
                break;
            case TraceKind.Answer:
                console.WriteLine();
                console.Write(new Panel(new Text(RunTrace.Clean(entry.Text)))
                    .Header("[bold green] Model answer [/]").RoundedBorder().BorderColor(Color.Green).Expand());
                break;
            case TraceKind.Summary:
                console.MarkupLine($"[teal]{label}[/]  {text}");
                break;
            case TraceKind.Completed:
                string status = mode == TraceMode.Playback ? "✓ Replayed (recorded totals)" : "✓ Completed";
                console.MarkupLine($"[green]{status}[/]  ·  {text}");
                break;
        }
    }

    private const int MAX_PLAYBACK_PAUSE_MS = 300;
}
