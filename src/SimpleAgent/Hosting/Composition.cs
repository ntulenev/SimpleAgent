using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SimpleAgent.Abstractions;
using SimpleAgent.Demo;
using SimpleAgent.Evaluation;
using SimpleAgent.Logic;
using SimpleAgent.Mcp;
using SimpleAgent.OpenAI;
using SimpleAgent.Terminal;
using SimpleAgent.Tools;
using Spectre.Console;

namespace SimpleAgent.Hosting;

/// <summary>Owns environment binding, option validation and application services.</summary>
internal static class Composition
{
    internal static IHost Build(Command command) => Build(command, new EnvironmentVariablesConfigurationSource());

    internal static IHost BuildDesktop(Command command, Action<IServiceCollection> configure) =>
        Build(command, new EnvironmentVariablesConfigurationSource(), configure);

    internal static IHost Build(Command command, IConfigurationSource settings,
        Action<IServiceCollection>? configure = null)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.Sources.Add(settings);
        bool plain = command.Plain || Console.IsOutputRedirected
            || builder.Configuration[NO_COLOR_VARIABLE] is not null;
        builder.Services.AddSingleton(AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = plain ? AnsiSupport.No : AnsiSupport.Detect,
            Interactive = plain ? InteractionSupport.No : InteractionSupport.Detect,
            ColorSystem = plain ? ColorSystemSupport.NoColors : ColorSystemSupport.Detect
        }));
        if (command.ReplayPath is not null)
        {
            builder.Services.AddSingleton<TraceDisplay>();
            return builder.Build();
        }

        var section = builder.Configuration.GetSection(SECTION);
        var apiKey = builder.Configuration[API_KEY_VARIABLE];
        builder.Services.AddOptions<OpenAiOptions>()
            .Bind(section)
            .PostConfigure(o => o.ApiKey = command.Demo ? "offline" : apiKey ?? string.Empty)
            .Validate(o => !string.IsNullOrWhiteSpace(o.ApiKey), "Set OPENAI_API_KEY to run a live task.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Model), "SimpleAgent__Model must contain a model ID.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.TranscriptionModel),
                "SimpleAgent__TranscriptionModel must contain a model ID.")
            .Validate(o => o.TimeoutSeconds is >= 1 and <= OpenAiOptions.MAX_TIMEOUT_SECONDS,
                $"SimpleAgent__TimeoutSeconds must be between 1 and {OpenAiOptions.MAX_TIMEOUT_SECONDS}.")
            .ValidateOnStart();

        builder.Services.AddOptions<RunOptions>()
            .Bind(section)
            .Validate(o => o.IsValid, $"SimpleAgent__MaxTurns must be between 1 and {RunOptions.MAX_TURNS}.")
            .ValidateOnStart();

        if (command.McpConfigPath is { } configPath)
        {
            var mcp = ReadMcpOptions(configPath);
            builder.Services.AddOptions<McpOptions>()
                .Configure(options => options.Servers = mcp.Servers?.ToDictionary(entry => entry.Key, entry =>
                    entry.Value is { } server ? server with
                    {
                        Env = ExpandMcpVariables(server.Env, builder.Configuration),
                        Headers = ExpandMcpVariables(server.Headers, builder.Configuration)
                    } : null))
                .Validate(options => options.Servers is not null,
                    "The MCP config must contain a 'mcpServers' object.")
                .Validate(options => options.Servers?.All(server => !string.IsNullOrWhiteSpace(server.Key)
                    && server.Value is { IsValid: true }) == true,
                    "Each MCP server must specify either a command with optional args and env, " +
                    "or an HTTPS/loopback HTTP URL with optional headers.")
                .ValidateOnStart();
        }

        builder.Logging.AddDebug();
        builder.Services.AddSingleton(_ =>
        {
            HttpMessageHandler handler = command.Demo ? new ReplayHandler(!plain) :
                new HttpClientHandler { AllowAutoRedirect = false };
            if (command.Evaluation is { } evaluation)
            {
                handler = new EvaluationBudget(evaluation.MaxRequests, handler);
            }

            return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        });
        builder.Services.AddSingleton<RunTrace>();
        if (command.Evaluation?.Report is not null)
        {
            builder.Services.AddSingleton(sp => new EvaluationObserver(sp.GetRequiredService<RunTrace>()));
            builder.Services.AddSingleton<IRunObserver>(sp => sp.GetRequiredService<EvaluationObserver>());
        }
        else
        {
            builder.Services.AddSingleton<IRunObserver>(sp => sp.GetRequiredService<RunTrace>());
        }

        builder.Services.AddSingleton<IResponseProgress>(sp => sp.GetRequiredService<RunTrace>());
        builder.Services.AddSingleton<IModelClient, ResponsesClient>();
        builder.Services.AddSingleton<TranscriptionClient>();
        builder.Services.AddSingleton(_ => new WebDocumentReader());
        builder.Services.AddSingleton<IOcrReader>(sp => new OcrReader(() => new TesseractOCR.Engine(
            Path.Combine(AppContext.BaseDirectory, "tessdata"), TesseractOCR.Enums.Language.English,
            TesseractOCR.Enums.EngineMode.LstmOnly, logger: sp.GetRequiredService<ILogger<OcrReader>>())));
        builder.Services.AddSingleton<IArchiveMemberReader, ArchiveReader>();
        builder.Services.AddSingleton<IEntityReader>(_ => new WikidataReader());
        builder.Services.AddSingleton<IWorksheetQueryReader, SqliteWorksheetReader>();
        builder.Services.AddSingleton<ILocalTools>(sp =>
        {
            var reader = command.Web && !command.Demo ? sp.GetRequiredService<WebDocumentReader>() : null;
            return new Toolbox(sp.GetRequiredService<TranscriptionClient>(),
                command.Report is { } report ? new MarkdownReportWriter(report) : null, reader, reader,
                sp.GetRequiredService<IOcrReader>(), sp.GetRequiredService<IArchiveMemberReader>(),
                sp.GetRequiredService<IWorksheetQueryReader>(),
                reader is null ? null : sp.GetRequiredService<IEntityReader>());
        });
        if (command.Clarify)
        {
            builder.Services.AddSingleton<IUserClarification>(_ => new ConsoleClarification(Console.In, Console.Error));
        }

        builder.Services.AddSingleton<ConsoleSession>();
        builder.Services.AddSingleton<AgentRunner>();
        configure?.Invoke(builder.Services);
        return builder.Build();
    }

    private static McpOptions ReadMcpOptions(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            return JsonSerializer.Deserialize<McpOptions>(file, _mcpJson)
                ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new ArgumentException("The MCP config must be valid JSON with recognized MCP settings.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            throw new ArgumentException("The MCP config file could not be opened.");
        }
    }

    private static Dictionary<string, string?>? ExpandMcpVariables(Dictionary<string, string?>? values,
        IConfiguration settings) => values?.ToDictionary(entry => entry.Key, entry =>
            entry.Value is { } template ? _mcpVariable.Replace(template, match =>
            {
                string name = match.Groups["name"].Value;
                return settings[name]
                    ?? throw new ArgumentException($"Set environment variable '{name}' referenced by the MCP config.");
            }) : null);

    private const string SECTION = "SimpleAgent";
    private const string API_KEY_VARIABLE = "OPENAI_API_KEY";
    private const string NO_COLOR_VARIABLE = "NO_COLOR";
    private static readonly JsonSerializerOptions _mcpJson = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private static readonly Regex _mcpVariable = new(@"\$\{(?<name>[A-Za-z_][A-Za-z0-9_]*)\}",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
}
