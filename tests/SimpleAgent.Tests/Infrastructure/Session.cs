using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Demo;
using SimpleAgent.Evaluation;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.OpenAI;
using SimpleAgent.Terminal;
using SimpleAgent.Tools;
using Spectre.Console;
using Xunit;

namespace SimpleAgent.Tests;

internal sealed class Session : IDisposable
{
    internal static IRunTrace CreateTrace(IAnsiConsole console)
    {
        using var services = TerminalServices(console).BuildServiceProvider();
        return services.GetRequiredService<IRunTrace>();
    }

    internal static async Task ReplayAsync(IAnsiConsole console, string path)
    {
        using var services = TerminalServices(console).BuildServiceProvider();
        await services.GetRequiredService<ITracePlayback>().ReplayAsync(path, default);
    }

    private static IServiceCollection TerminalServices(IAnsiConsole console) => new ServiceCollection()
        .AddSingleton(console)
        .AddSingleton<ITraceRenderer, TraceDisplay>()
        .AddSingleton<ITracePlayback, TraceDisplay>()
        .AddSingleton<IRunTrace, RunTrace>();

    public Session(HttpMessageHandler handler, int maxTurns = 6, int timeoutSeconds = 120, bool interactive = false,
        IReportWriter? reports = null, IWebDocumentReader? documents = null, IWebPageReader? pages = null,
        IOcrReader? ocr = null, bool observeEvaluation = false, IEntityReader? entities = null,
        IUserClarification? clarification = null, IConversationStore? store = null)
    {
        var console = CreateConsole(Output, interactive);
        _client = new HttpClient(handler);
        var options = Options.Create(new OpenAiOptions { ApiKey = "fixture", TimeoutSeconds = timeoutSeconds });
        var runOptions = Options.Create(new RunOptions { MaxTurns = maxTurns });
        var services = TerminalServices(console)
            .AddSingleton(options)
            .AddSingleton(runOptions)
            .AddSingleton<ILogger<AgentRunner>>(Logger)
            .AddSingleton<IEvaluationObserver>(sp => new EvaluationObserver(sp.GetRequiredService<IRunTrace>()))
            .AddSingleton<IRunObserver>(sp => observeEvaluation
                ? sp.GetRequiredService<IEvaluationObserver>() : sp.GetRequiredService<IRunTrace>())
            .AddSingleton<IModelClient>(sp => TestAgentFactory.Client(_client, options,
                sp.GetRequiredService<IRunTrace>()))
            .AddSingleton<ILocalTools>(sp => TestAgentFactory.Tools(
                new TranscriptionClient(_client, options, sp.GetRequiredService<IRunTrace>()),
                _readers, reports, documents, pages, ocr, entities))
            .AddSingleton<IAgentRunner, AgentRunner>()
            .AddSingleton<IAttachmentLoader>(AttachmentLoaderFactory.Default)
            .AddSingleton<ITaskSession, ConsoleSession>();
        services.AddSingleton(store ?? TestAgentFactory.Conversations());
        if (clarification is not null)
        {
            services.AddSingleton(clarification);
        }
        _services = services.BuildServiceProvider();
        Observer = _services.GetRequiredService<IEvaluationObserver>();
        Runner = _services.GetRequiredService<IAgentRunner>();
        ConsoleSession = _services.GetRequiredService<ITaskSession>();
    }

    internal static IAnsiConsole CreateConsole(TextWriter output, bool interactive = false)
    {
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(output),
            Enrichment = new ProfileEnrichment { UseDefaultEnrichers = false },
            Ansi = interactive ? AnsiSupport.Yes : AnsiSupport.No,
            ColorSystem = interactive ? ColorSystemSupport.Detect : ColorSystemSupport.NoColors,
            Interactive = interactive ? InteractionSupport.Yes : InteractionSupport.No
        });
        console.Profile.Width = TRACE_WIDTH;
        return console;
    }

    public void Dispose()
    {
        _services.Dispose();
        _client.Dispose();
        _readers.Dispose();
        Output.Dispose();
    }

    public StringWriter Output { get; } = new();
    public ITaskSession ConsoleSession { get; }
    public IAgentRunner Runner { get; }
    public IEvaluationObserver Observer { get; }
    public RecordingLogger<AgentRunner> Logger { get; } = new();
    private const int TRACE_WIDTH = 180;
    private readonly ReaderFixture _readers = new();
    private readonly HttpClient _client;
    private readonly ServiceProvider _services;
}
