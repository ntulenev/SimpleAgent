using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SimpleAgent.Evaluation;
using SimpleAgent.Hosting;
using SimpleAgent.Mcp;
using SimpleAgent.Terminal;

namespace SimpleAgent;

/// <summary>Starts one agent session and maps its outcome to a shell exit code.</summary>
internal static class Program
{
    private static Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        return RunAsync(args, Composition.Build);
    }

    internal static async Task<int> RunAsync(string[] args, Func<Command, IHost> buildHost)
    {
        if (args.Length == 0 || args is ["--help"] or ["-h"] or ["help"])
        {
            Console.WriteLine(HELP);
            return 0;
        }

        try
        {
            Command command = Command.Parse(args);
            using IHost host = buildHost(command);
            try
            {
                await host.StartAsync();
            }
            catch (InvalidOperationException ex) when (ex.InnerException is FormatException or ArgumentException)
            {
                Console.Error.WriteLine("Setup error · Check the numeric SimpleAgent environment settings.");
                return SETUP_ERROR;
            }
            catch (AggregateException ex) when (ex.InnerExceptions.All(error => error is OptionsValidationException))
            {
                foreach (var error in ex.InnerExceptions)
                {
                    Console.Error.WriteLine($"Setup error · {RunTrace.Clean(error.Message)}");
                }

                return SETUP_ERROR;
            }

            var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
            try
            {
                if (command.ReplayPath is { } path)
                {
                    var display = host.Services.GetRequiredService<TraceDisplay>();
                    await display.ReplayAsync(path, lifetime.ApplicationStopping);
                }
                else
                {
                    var session = host.Services.GetRequiredService<ConsoleSession>();
                    if (command.Evaluation is not null)
                    {
                        await GaiaEvaluation.RunAsync(command, session, host.Services.GetService<EvaluationObserver>(),
                            lifetime.ApplicationStopping);
                    }
                    else
                    {
                        var token = lifetime.ApplicationStopping;
                        await using var tools = command.McpConfigPath is null ? null
                            : await McpToolSession.OpenAsync(
                                host.Services.GetRequiredService<IOptions<McpOptions>>(), token);
                        await session.RunAsync(command, token, tools);
                    }
                }
            }
            finally
            {
                await host.StopAsync();
            }

            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Run cancelled.");
            return CANCELLED;
        }
        catch (Exception ex) when (ex is ArgumentException or OptionsValidationException)
        {
            Console.Error.WriteLine($"Setup error · {RunTrace.Clean(ex.Message)}");
            return SETUP_ERROR;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException
            or JsonException or InvalidOperationException or TimeoutException or KeyNotFoundException
            or InvalidDataException or FormatException)
        {
            Console.Error.WriteLine($"Run failed · {RunTrace.Clean(ex.Message)}");
            return RUN_ERROR;
        }
    }

    private const int RUN_ERROR = 1;
    private const int SETUP_ERROR = 2;
    private const int CANCELLED = 130;
    private const string HELP = """
        SimpleAgent  /  Run inspector

          eval gaia --dataset path [--output path]  Evaluate a local Parquet or JSONL split
                    [--limit N] [--id ID]           Default 2 tasks; repeat --id to select tasks
                    [--max-requests N] [--no-web]   Default 8 model requests across the batch
                    [--report metrics.jsonl]       Save per-task scores, tool calls, errors, turns and tokens
          demo [--plain]                            Replay a research task offline
          replay recording.jsonl [--plain]          Play a recorded run offline
          ask "question" [--file path] [--no-web]   Run a task with OpenAI
                         [--clarify]                Allow one question and read the reply from stdin
                         [--mcp-config path]       Load MCP servers from a local JSON file
                         [--record run.jsonl]       Record visible events for offline replay
                         [--out file.md]            Export a Markdown report to a new file
                         [--plain]                  Disable color and animation

        Set OPENAI_API_KEY for live tasks. Attach text or JSON (32 KiB), CSV/XLSX (4 MiB), PNG/JPEG, DOCX or PDF (2 MiB).
        Attach a local ZIP (4 MiB) to list files and open selected text, JSON, PDF, CSV or XLSX entries.
        Include a public HTTPS link to read an HTML page, PDF, CSV or XLSX. --no-web disables built-in web tools.
        WAV/MP3 voice notes: up to 30 seconds, one OpenAI transcription attempt per task.
        Press Ctrl+C to cancel. Use --help to show this guide.
        """;
}
