using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SimpleAgent.Execution;
using SimpleAgent.Hosting;
using SimpleAgent.Terminal;

namespace SimpleAgent;

/// <summary>Starts one agent session and maps its outcome to a shell exit code.</summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length == 0 || args is ["--help"] or ["-h"] or ["help"])
        {
            Console.WriteLine(HELP);
            return 0;
        }

        try
        {
            Command command = Command.Parse(args);
            using IHost host = Composition.Build(command);
            try
            {
                await host.StartAsync();
            }
            catch (InvalidOperationException ex) when (ex.InnerException is FormatException or ArgumentException)
            {
                Console.Error.WriteLine("Setup error · Check the numeric SimpleAgent environment settings.");
                return SETUP_ERROR;
            }
            var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
            try
            {
                await host.Services.GetRequiredService<AgentRunner>().RunAsync(command, lifetime.ApplicationStopping);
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

          demo [--plain]                            Replay a research task offline
          ask "question" [--file path] [--no-web]   Run a task with OpenAI
                         [--plain]                  Disable color and animation

        Set OPENAI_API_KEY for live tasks. Attach one UTF-8 text or CSV file up to 32 KiB.
        Press Ctrl+C to cancel. Use --help to show this guide.
        """;
}
