using System.Globalization;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SimpleAgent.Evaluation;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.OpenAI;

namespace AutonomousPilot;

/// <summary>Isolates each attempt from chat settings, saved tasks, web access and external tools.</summary>
internal static class Composition
{
    internal static IHost Build(string root, Meter meter, bool live) => Create(root, meter, live);

    internal static IHost RestartHost(string root, RestartTransport transport) => Create(root, transport, false);

    private static IHost Create(string root, HttpMessageHandler transport, bool live)
    {
        var settings = new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?>
            {
                [AgentHost.API_KEY_VARIABLE] = live
                    ? Environment.GetEnvironmentVariable(AgentHost.API_KEY_VARIABLE) : "offline",
                [PREFIX + nameof(OpenAiOptions.Model)] = MODEL,
                [PREFIX + nameof(RunOptions.MaxTurns)] = LIMIT.ToString(CultureInfo.InvariantCulture),
                [POLICY + nameof(AgentPolicies.WebSearch)] = nameof(ToolPermission.Deny),
                [POLICY + nameof(AgentPolicies.WebRead)] = nameof(ToolPermission.Deny),
                [POLICY + nameof(AgentPolicies.FileWrite)] = nameof(ToolPermission.Deny),
                [POLICY + nameof(AgentPolicies.ExternalMcp)] = nameof(ToolPermission.Deny)
            }
        };
        return SimpleAgent.Hosting.Composition.Build(Command.Parse(["ask", "Pilot", "--no-web", "--plain"]),
            settings, services =>
            {
                services.AddSingleton<IModelConnection>(_ =>
                {
                    var budget = new EvaluationBudget(LIMIT, transport);
                    return new ModelConnection(live || transport is Meter { Trace.RetryEnabled: true }
                        ? new OverloadRetry(budget, playback: !live) : budget);
                });
                services.AddSingleton<IOptions<WorkOptions>>(Options.Create(new WorkOptions
                {
                    Root = root,
                    MaxRequests = LIMIT
                }));
            });
    }

    private const string PREFIX = AgentHost.SECTION + ":";
    private const string POLICY = PREFIX + nameof(RunOptions.AgentPolicies) + ":";
    internal const int LIMIT = 10;
    internal const string MODEL = "gpt-5.4-mini";
}
