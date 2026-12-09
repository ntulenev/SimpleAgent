using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SimpleAgent.Demo;
using SimpleAgent.Execution;
using SimpleAgent.OpenAI;
using SimpleAgent.Terminal;
using Spectre.Console;

namespace SimpleAgent.Hosting;

/// <summary>Owns environment binding, option validation and application services.</summary>
internal static class Composition
{
    internal static IHost Build(Command command)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddEnvironmentVariables();
        var section = builder.Configuration.GetSection(AgentOptions.SECTION);
        var apiKey = builder.Configuration[API_KEY_VARIABLE];
        builder.Services.AddOptions<AgentOptions>()
            .Bind(section)
            .PostConfigure(o => o.ApiKey = command.Demo ? "offline" : apiKey ?? string.Empty)
            .Validate(o => !string.IsNullOrWhiteSpace(o.ApiKey), "Set OPENAI_API_KEY to run a live task.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Model), "SimpleAgent__Model must contain a model ID.")
            .Validate(o => o.MaxTurns is >= 1 and <= AgentOptions.MAX_TURNS,
                $"SimpleAgent__MaxTurns must be between 1 and {AgentOptions.MAX_TURNS}.")
            .Validate(o => o.TimeoutSeconds is >= 1 and <= AgentOptions.MAX_TIMEOUT_SECONDS,
                $"SimpleAgent__TimeoutSeconds must be between 1 and {AgentOptions.MAX_TIMEOUT_SECONDS}.")
            .ValidateOnStart();

        bool plain = command.Plain || Console.IsOutputRedirected
            || builder.Configuration[NO_COLOR_VARIABLE] is not null;
        builder.Services.AddSingleton(AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = plain ? AnsiSupport.No : AnsiSupport.Detect,
            Interactive = plain ? InteractionSupport.No : InteractionSupport.Detect,
            ColorSystem = plain ? ColorSystemSupport.NoColors : ColorSystemSupport.Detect
        }));
        builder.Logging.AddDebug();
        builder.Services.AddSingleton(_ => new HttpClient(command.Demo ? new ReplayHandler(!plain) :
            new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan });
        builder.Services.AddSingleton<RunTrace>();
        builder.Services.AddSingleton<ResponsesClient>();
        builder.Services.AddSingleton<AgentRunner>();
        return builder.Build();
    }

    private const string API_KEY_VARIABLE = "OPENAI_API_KEY";
    private const string NO_COLOR_VARIABLE = "NO_COLOR";
}
