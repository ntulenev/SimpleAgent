using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using SimpleAgent.Models.Runs;

namespace SealBot.Performance;

/// <summary>Runs a single offline scenario in an isolated STA process using the actual chat window.</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        using var process = Process.GetCurrentProcess();
        if (args is ["topics"])
        {
            Console.WriteLine(JsonSerializer.Serialize(MeasureTopics(process)));
            return 0;
        }

        if (args is not [string scenario] ||
            scenario is not ("plain" or "markdown" or "checklist" or "trace" or "lifecycle" or "startup" or "scroll"))
        {
            Console.Error.WriteLine("Choose plain, markdown, checklist, trace, lifecycle, startup, scroll or topics.");
            return 1;
        }

        var started = process.StartTime.ToUniversalTime();
        long start = Stopwatch.GetTimestamp();
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        long initialized = Stopwatch.GetTimestamp();
        var model = new ConversationViewModel(feedback => new ChatSession(feedback), app,
            new DispatcherSynchronizationContext(app.Dispatcher));
        long composed = Stopwatch.GetTimestamp();
        var window = new MainWindow(model)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        long constructed = Stopwatch.GetTimestamp();
        window.Left = SystemParameters.VirtualScreenLeft - window.Width - 1;
        window.Top = SystemParameters.VirtualScreenTop;
        int exitCode = 1;
        window.ContentRendered += RunScenario;
        window.Closed += (_, _) => app.Dispatcher.InvokeShutdown();
        app.MainWindow = window;
        window.Show();
        Dispatcher.Run();
        return exitCode;

        async void RunScenario(object? sender, EventArgs e)
        {
            window.ContentRendered -= RunScenario;
            try
            {
                double startupMs = (DateTime.UtcNow - started).TotalMilliseconds;
                if (app.Windows.Count != 1 || app.MainWindow != window || app.IsDark)
                {
                    throw new InvalidOperationException("Expected only the offscreen window with the default theme.");
                }
                if (scenario == "startup")
                {
                    long rendered = Stopwatch.GetTimestamp();
                    var sample = new
                    {
                        StartupMs = startupMs,
                        ResourcesMs = Stopwatch.GetElapsedTime(start, initialized).TotalMilliseconds,
                        ModelMs = Stopwatch.GetElapsedTime(initialized, composed).TotalMilliseconds,
                        WindowMs = Stopwatch.GetElapsedTime(composed, constructed).TotalMilliseconds,
                        ShowMs = Stopwatch.GetElapsedTime(constructed, rendered).TotalMilliseconds,
                        AllocatedBytes = GC.GetAllocatedBytesForCurrentThread()
                    };
                    await StartupAudit.VerifyConnectionsAsync(window, model);
                    Console.WriteLine(JsonSerializer.Serialize(sample));
                    exitCode = 0;
                    return;
                }
                var audit = new TranscriptAudit(window, model, process);
                object result = scenario switch
                {
                    "trace" => await TraceAudit.RunAsync(window.TranscriptList, model.Transcript),
                    "lifecycle" => await new SessionAudit(model.Transcript, audit, process).RunAsync(),
                    "scroll" => await new ScrollAudit(window.TranscriptList, audit, process).RunAsync(),
                    _ => await audit.MeasureAsync(scenario, startupMs)
                };
                Console.WriteLine(JsonSerializer.Serialize(result));
                exitCode = 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
            }
            finally
            {
                window.Close();
            }
        }
    }

    private static Measurement[] MeasureTopics(Process process)
    {
        var baseline = Measurement.Capture(process, "baseline", []);
        double first = DetectTopic();
        var initialized = Measurement.Capture(process, "first", [first]);
        var warm = Enumerable.Range(0, REPEATS).Select(_ => DetectTopic()).ToList();
        return [baseline, initialized, Measurement.Capture(process, "repeat", warm)];
    }

    private static double DetectTopic()
    {
        long start = Stopwatch.GetTimestamp();
        var topic = DesktopTopics.Detect("Review batch 0.");
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (topic != DesktopTopic.Default)
        {
            throw new InvalidOperationException("The fixture must exercise the default topic path.");
        }
        return elapsed;
    }

    private const int REPEATS = 100;
}
