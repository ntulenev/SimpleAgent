using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;
using SimpleAgent.OpenAI;

namespace SimpleAgent.Tests;

internal static class WorkFixture
{
    internal static IHost Create(string root, ScriptedHandler handler, int requests = 24, bool priced = false,
        string? config = null, ISubscriptionProvider? codex = null, SimpleAgent.Logic.RunOptions? run = null,
        SimpleAgent.Abstractions.IAttachmentLoader? loader = null,
        IEnumerable<KeyValuePair<string, string?>>? routing = null) =>
        Composition.Build(Command.Parse(codex is null ? ["task", "start", "job", "Goal"]
            : ["chatgpt", "task", "start", "job", "Goal"]), new MemoryConfigurationSource
            {
                InitialData = new Dictionary<string, string?>
                {
                    ["OPENAI_API_KEY"] = "fixture",
                    ["SimpleAgent:Tasks:McpConfig"] = config
                }.Concat(routing ?? [])
            }, services =>
            {
                services.AddSingleton<IOptions<MemoryOptions>>(Options.Create(new MemoryOptions { Root = root }));
                services.AddSingleton<IModelConnection>(_ => new ModelConnection(handler));
                services.AddSingleton<IOptions<WorkOptions>>(Options.Create(
                    new WorkOptions
                    {
                        Root = root,
                        MaxRequests = requests,
                        InputUsdPerMillion = priced ? 1 : null,
                        OutputUsdPerMillion = priced ? 2 : null
                    }));
                if (loader is not null)
                {
                    services.AddSingleton(loader);
                }
                if (run is not null)
                {
                    services.AddSingleton(Options.Create(run));
                }
                if (codex is not null)
                {
                    services.AddSingleton<Microsoft.Extensions.AI.IChatClient>(codex);
                }
            });

    internal const string PLAN = """
        {"id":"plan","status":"completed","object":"response","model":"gpt-5.4-mini",
         "usage":{"input_tokens":5,"output_tokens":2,"total_tokens":7},
         "output":[{"type":"message","role":"assistant","id":"msg_a","status":"completed",
         "content":[{"type":"output_text","text":"{\"steps\":[\"Compute\",\"Explain\"]}","annotations":[]}]}]}
        """;
}
