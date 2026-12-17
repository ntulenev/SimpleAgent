using System.Net;
using System.Text;
using System.Text.Json;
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
    internal static IRunTrace CreateTrace(IAnsiConsole console) => new RunTrace(console, new TraceDisplay(console));

    public Session(HttpMessageHandler handler, int maxTurns = 6, int timeoutSeconds = 120, bool interactive = false,
        IReportWriter? reports = null, IWebDocumentReader? documents = null, IWebPageReader? pages = null,
        IOcrReader? ocr = null, bool observeEvaluation = false, IEntityReader? entities = null,
        IUserClarification? clarification = null, IConversationStore? store = null)
    {
        var console = CreateConsole(Output, interactive);
        _client = new HttpClient(handler);
        var options = Options.Create(new OpenAiOptions { ApiKey = "fixture", TimeoutSeconds = timeoutSeconds });
        var runOptions = Options.Create(new RunOptions { MaxTurns = maxTurns });
        var trace = Session.CreateTrace(console);
        Observer = new EvaluationObserver(trace);
        Runner = new AgentRunner(new ResponsesClient(_client, options, trace),
            new Toolbox(new TranscriptionClient(_client, options, trace), reports, documents, pages, ocr,
                _readers.Archives, _readers.Worksheets, entities),
            observeEvaluation ? Observer : trace, runOptions, Logger);
        ConsoleSession = new ConsoleSession(Runner, trace, options,
            store ?? new ConversationStore(Options.Create(new SessionOptions())), AttachmentLoaderFactory.Default,
            clarification);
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
        _client.Dispose();
        _readers.Dispose();
        Output.Dispose();
    }

    public StringWriter Output { get; } = new();
    public ConsoleSession ConsoleSession { get; }
    public AgentRunner Runner { get; }
    public EvaluationObserver Observer { get; }
    public RecordingLogger<AgentRunner> Logger { get; } = new();
    private const int TRACE_WIDTH = 180;
    private readonly ReaderFixture _readers = new();
    private readonly HttpClient _client;
}
