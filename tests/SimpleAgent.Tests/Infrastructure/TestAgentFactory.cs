using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.OpenAI;
using SimpleAgent.Terminal;
using SimpleAgent.Tools;

namespace SimpleAgent.Tests;

internal static class TestAgentFactory
{
    internal static IModelClient Client(HttpClient http, IOptions<OpenAiOptions> options, IRunTrace trace) =>
        new ResponsesClient(http, options, trace);

    internal static IConversationStore Conversations() => new ConversationStore(Options.Create(new SessionOptions()));

    internal static ILocalTools Tools(ITranscriptionClient transcription, ReaderFixture readers,
        IReportWriter? reports, IWebDocumentReader? documents, IWebPageReader? pages, IOcrReader? ocr,
        IEntityReader? entities) =>
        new Toolbox(transcription, reports, documents, pages, ocr, readers.Archives, readers.Worksheets, entities);

    internal static IAgentRunner Create(IModelClient client, ILocalTools tools, IRunObserver observer,
        IOptions<RunOptions> options, ILogger<AgentRunner> logger, IRunJournal? journal = null,
        IReviewAgent? reviewer = null)
    {
        ArgumentNullException.ThrowIfNull(logger);
        var services = new ServiceCollection()
            .AddSingleton(client)
            .AddSingleton(tools)
            .AddSingleton(observer)
            .AddSingleton(options)
            .AddSingleton(logger)
            .AddSingleton<IAgentRunner, AgentRunner>();
        if (journal is not null)
        {
            services.AddSingleton(journal);
        }
        if (reviewer is not null)
        {
            services.AddSingleton(reviewer);
        }
        // The doubles are caller-owned instances and the runner does not retain the provider.
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IAgentRunner>();
    }
}
