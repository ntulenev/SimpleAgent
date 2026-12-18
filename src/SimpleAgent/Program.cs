using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SimpleAgent.Durability;
using SimpleAgent.Evaluation;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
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
                if (command.Work is { } work)
                {
                    var state = await work.ExecuteAsync(host.Services, lifetime.ApplicationStopping);
                    if (work.Live && state is WorkState.Paused or WorkState.NeedsReview or WorkState.WaitingForInput)
                    {
                        return PAUSED;
                    }
                    if (work.Live && state == WorkState.Cancelled)
                    {
                        return CANCELLED;
                    }
                }
                else if (command.Memory is { } memory)
                {
                    var store = host.Services.GetRequiredService<IMemoryWorkspace>();
                    foreach (string line in await memory.RunAsync(store, lifetime.ApplicationStopping))
                    {
                        Console.WriteLine(RunTrace.Clean(line));
                    }
                }
                else if (command.Comparison is { } pair)
                {
                    Console.WriteLine(TraceComparison.Compare(pair.Before, pair.After));
                }
                else if (command.ReplayPath is { } path)
                {
                    var display = host.Services.GetRequiredService<ITracePlayback>();
                    await display.ReplayAsync(path, lifetime.ApplicationStopping);
                }
                else if (command.Plan)
                {
                    var planner = host.Services.GetRequiredService<IPlanRunner>();
                    var plan = await planner.PlanAsync(command.Question, lifetime.ApplicationStopping);
                    Console.WriteLine(RunTrace.Clean(plan));
                }
                else
                {
                    var session = host.Services.GetRequiredService<ITaskSession>();
                    if (command.Evaluation is not null)
                    {
                        await GaiaEvaluation.RunAsync(command, session, host.Services.GetService<IEvaluationObserver>(),
                            lifetime.ApplicationStopping);
                    }
                    else
                    {
                        var token = lifetime.ApplicationStopping;
                        await using var tools = command.McpConfigPath is null ? null
                            : await AgentHost.ConnectAsync(host.Services, token);
                        if (command.Interactive)
                        {
                            Console.Error.WriteLine("ChatGPT · Enter a message or /exit.");
                            while (await Console.In.ReadLineAsync(token) is { } line && line != "/exit")
                            {
                                if (!string.IsNullOrWhiteSpace(line))
                                {
                                    await session.RunAsync(command with { Question = line }, token, tools);
                                }
                            }
                        }
                        else
                        {
                            await session.RunAsync(command, token, tools);
                        }
                    }
                }
            }
            finally
            {
                await host.StopAsync();
            }

            return 0;
        }
        catch (ResearchPausedException)
        {
            Console.WriteLine("Task paused. Repeat the same question and options with --resume NAME.");
            return PAUSED;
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

    private const int PAUSED = 3;
    private const int RUN_ERROR = 1;
    private const int SETUP_ERROR = 2;
    private const int CANCELLED = 130;
    private const string HELP = """
        SimpleAgent  /  Run inspector

          eval gaia --dataset path [--output path]  Evaluate a local Parquet or JSONL split
                    [--skill DIR]                   Apply one trusted local SKILL.md
                    [--auto]                        Choose a mode per task using local rules
                    [--team]                        Experimental independent review
                    [--workflow]                    Require evidence before grading each answer
                    [--limit N] [--id ID]           Default 2 tasks; repeat --id to select tasks
                    [--max-requests N] [--no-web]   Default 8 model requests across the batch
                    [--report metrics.jsonl]       Save per-task scores, tool calls, errors, turns and tokens
                    [--evaluation-store folder]    Also store Microsoft evaluation results for this report
          task start NAME [--web] [--file path] [--plan-only] "goal"   Run a saved research plan
          task list | task show NAME              Inspect saved tasks without a model
          task pause|resume|retry|cancel NAME     Control a saved task
          task start NAME [--skill DIR] [--knowledge FILE] [--profile NAME] GOAL
          task start NAME --adaptive GOAL        Select Single or a checked plan for local files
          task start NAME --validate GOAL        Require evidence and allow bounded repair
          task start NAME --parallel GOAL        Run independent reads together
          task start NAME --mcp GOAL             Connect task-specific MCP tools
          task approve|deny NAME ID              Decide a pending tool invocation from another terminal
          task schedule NAME UTC once|daily|weekly PRIORITY   Queue a reviewed plan (UTC yyyy-MM-ddTHH:mmZ)
          task schedules | task unschedule NAME   Inspect or remove future triggers
          task worker                            Run the independent schedule worker until Ctrl+C
          task answer NAME TEXT                  Save a clarification offline and pause
          task evidence NAME                     Inspect step sources and claims as JSON
          task stats NAME                        Print content-free JSON usage and timing data
          task replan NAME                       Regenerate the pending plan for review
          task edit NAME "step" ["step" ...]      Replace only the pending steps
          task export NAME report.md              Save a completed answer to a new file
          memory PROFILE add KIND "text"          Save a fact, preference, decision or episode
          memory PROFILE show ID                  Inspect a note and its source
          memory PROFILE list|search "query"      Inspect local notes
          memory PROFILE find "query"             Rank related notes using words and optional local embeddings
          memory PROFILE edit ID "text"           Replace the text of one saved note
          memory PROFILE forget ID                Delete one local note
          Append --keep-both to add or edit to accept possible conflicts.
          chatgpt [question] [ask options]        Run the agent via ChatGPT sign-in with Codex
          chatgpt plan [options] "goal"            Plan via ChatGPT
          chatgpt eval gaia [options]             Evaluate via ChatGPT
          demo [--plain] [--record run.jsonl]       Replay a research task offline
          plan [--session NAME | --skill DIR] "goal"  Draft a plan with history or a local skill
          compare before.jsonl after.jsonl          Compare two recordings offline
          replay recording.jsonl [--plain]          Play a recorded run offline
          ask "question" [--file path] [--no-web]   Run a research task
                         [--clarify]                Allow one question and per-call approvals on stdin
                         [--skill DIR]              Apply one trusted local SKILL.md
                         [--auto]                   Choose a mode using local rules
                         [--team]                   Experimental independent review
                         [--workflow]               Verify evidence with one bounded repair pass
                         [--checkpoint NAME]        Start durable Responses research
                         [--resume NAME]            Continue the exact checkpointed task
                         [--pause-after N]          Pause after N total turns if more work remains
                         [--memory PROFILE]         Recall matching local notes
                         [--session NAME]           Continue a named provider conversation
                         [--mcp-config path]       Load MCP servers from a local JSON file
                         [--record run.jsonl]       Record visible events for offline replay
                         [--out file.md]            Export a Markdown report to a new file
                         [--plain]                  Disable color and animation

        Set OPENAI_API_KEY for API tasks. Attach text or JSON (32 KiB), CSV/XLSX (4 MiB), PNG/JPEG, DOCX or PDF (2 MiB).
        Attach a local ZIP (4 MiB) to list files and open selected text, JSON, PDF, CSV or XLSX entries.
        Include a public HTTPS link to read an HTML page, PDF, CSV or XLSX. --no-web disables built-in web tools.
        WAV/MP3 voice notes: up to 30 seconds, one OpenAI transcription attempt per task.
        Press Ctrl+C to cancel. Use --help to show this guide.
        """;
}
