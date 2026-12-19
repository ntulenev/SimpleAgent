using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using SimpleAgent.Abstractions;
using SimpleAgent.Logic;
using SimpleAgent.Mcp;
using SimpleAgent.Models.Documents;
using SimpleAgent.OpenAI;
using SimpleAgent.Tools;

namespace SimpleAgent.Hosting;

/// <summary>Registers the common agent services independently of the caller's user interface.</summary>
public static class AgentHost
{
    /// <summary>Registers shared adapters while the caller selects output and transport.</summary>
    /// <param name="builder">The host being composed.</param>
    /// <param name="demo">Whether to use offline settings.</param>
    /// <param name="web">Whether external document reads are allowed.</param>
    /// <param name="mcpPath">An optional path to the MCP settings.</param>
    /// <param name="transport">Creates the handler owned by this host.</param>
    public static void Register(HostApplicationBuilder builder, bool demo, bool web, string? mcpPath,
        Func<HttpMessageHandler> transport) => Register(builder, demo, web, mcpPath, transport, TimeProvider.System);

    /// <summary>Registers shared adapters while the caller selects output and transport.</summary>
    /// <param name="builder">The host being composed.</param>
    /// <param name="demo">Whether to use offline settings.</param>
    /// <param name="web">Whether external document reads are allowed.</param>
    /// <param name="mcpPath">An optional path to the MCP settings.</param>
    /// <param name="transport">Creates the handler owned by this host.</param>
    /// <param name="timeProvider">The clock used for local calendar dates in desktop prompts.</param>
    public static void Register(HostApplicationBuilder builder, bool demo, bool web, string? mcpPath,
        Func<HttpMessageHandler> transport, TimeProvider timeProvider)
        => Register(builder, demo, web, mcpPath, transport, timeProvider, null);

    internal static void Register(HostApplicationBuilder builder, bool demo, bool web, string? mcpPath,
        Func<HttpMessageHandler> transport, TimeProvider timeProvider,
        Func<IServiceProvider, ISubscriptionProvider>? codex, bool checkpoint = false)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        var section = builder.Configuration.GetSection(SECTION);
        var apiKey = builder.Configuration[API_KEY_VARIABLE];
        RegisterMemory(builder);
        RegisterTasks(builder);
        builder.Services.AddSingleton<IAgentRegistry, AgentRegistry>();
        builder.Services.AddSingleton<ILocalRecall, MemoryStore>();
        RegisterSkills(builder.Services);
        builder.Services.AddTransient<IWorkResources, WorkResources>();
        builder.Services.AddTransient<IPlanningClientFactory, PlanningClientFactory>();
        builder.Services.AddTransient<IWorkPipeline, WorkPipeline>();
        builder.Services.AddTransient<IWorkEngine, WorkEngine>();
        builder.Services.AddTransient<IWorkStepRunner>(sp => new WorkStepRunner(
            sp.GetRequiredService<IWorkRepository>(), sp.GetRequiredService<IOptions<RunOptions>>(),
            sp.GetRequiredService<IAgentRegistry>(),
            (observer, options, role) =>
            {
                var route = sp.GetRequiredService<ITeamRouter>().Resolve(role);
                return new AgentRunner(
                    new ResponsesClient(route.Client, route.Settings, sp.GetRequiredService<IResponseProgress>(),
                        timeProvider),
                    sp.GetRequiredService<ILocalTools>(), observer, options,
                    sp.GetRequiredService<ILogger<AgentRunner>>(),
                    sp.GetRequiredService<IRunToolDispatcherFactory>(),
                    sp.GetRequiredService<SimpleAgent.Skills.ISkillLoader>());
            }));
        var taskConfig = builder.Configuration.GetSection(TASK_SECTION)[TASK_MCP_CONFIG];
        builder.Services.AddOptions<WorkConnections>().Configure(options =>
        {
            if (!string.IsNullOrWhiteSpace(taskConfig))
            {
                options.Settings = new McpOptions { Servers = TaskServers(taskConfig, builder.Configuration) };
            }
        }).Validate(options => options.Settings is null || options.Settings.Servers is { Count: > 0 } servers
            && servers.All(s => !string.IsNullOrWhiteSpace(s.Key) && s.Value is { IsValid: true, Tools.Length: > 0 }),
            "Every task MCP server requires an explicit tools allowlist.").ValidateOnStart();
        builder.Services.AddOptions<SessionOptions>().Bind(section)
            .Validate(o => o.IsValid, "Use 1â€“64 ASCII letters, digits, hyphens or underscores for the session.")
            .ValidateOnStart();
        // Resetting the desktop conversation before host startup must not resolve live credentials.
        bool localHistory = codex is null && !demo
            && !string.IsNullOrEmpty(section[nameof(OpenAiOptions.ChatEndpoint)]);
        builder.Services.AddSingleton<IConversationStore>(sp =>
        {
            var sessions = sp.GetRequiredService<IOptions<SessionOptions>>();
            if (localHistory && sessions.Value.SessionName is not null)
            {
                throw new InvalidOperationException("Chat history is in memory. Omit the named research session.");
            }
            return new ConversationStore(sessions, codex is not null);
        });
        builder.Services.AddTransient<IAgentSessionStore, PlanningSessionStore>();
        // Avoid binding API-only values (including malformed endpoint URIs) for a subscription.
        IConfiguration modelSettings = codex is null ? section : new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [nameof(OpenAiOptions.TimeoutSeconds)] = section[nameof(OpenAiOptions.TimeoutSeconds)],
                [nameof(OpenAiOptions.ResearchContextTokens)] = section[nameof(OpenAiOptions.ResearchContextTokens)],
                [nameof(OpenAiOptions.MaxToolResultTokens)] = section[nameof(OpenAiOptions.MaxToolResultTokens)]
            }.Where(pair => pair.Value is not null)).Build();
        builder.Services.AddOptions<OpenAiOptions>()
            .Bind(modelSettings)
            .PostConfigure(o =>
            {
                o.UseCodex = codex is not null;
                if (demo || o.UseCodex)
                {
                    o.ChatEndpoint = null;
                }
                o.ApiKey = demo ? "offline" : !o.UseCodex
                    && o.ChatEndpoint is null ? apiKey ?? string.Empty : string.Empty;
            })
            .PostConfigure<IOptions<SessionOptions>>((o, sessions) =>
                o.PersistCodex = o.UseCodex && (sessions.Value.SessionName is not null || checkpoint))
            .Validate(o => o.IsValidContext, "SimpleAgent__ResearchContextTokens must be at least 2048 " +
                "and SimpleAgent__MaxToolResultTokens must be at least 128 when supplied.")
            .Validate(o => o.IsValidChatEndpoint, "SimpleAgent__ChatEndpoint requires an HTTPS base ending in / " +
                "and SimpleAgent__ChatApiKey. Loopback also allows HTTP and an omitted key.")
            .Validate(o => o.UseCodex || o.ChatEndpoint is not null || !string.IsNullOrWhiteSpace(o.ApiKey),
                "Set OPENAI_API_KEY to run a live task.")
            .Validate(o => o.UseCodex || !string.IsNullOrWhiteSpace(o.Model),
                "SimpleAgent__Model must contain a model ID.")
            .Validate(o => o.UseCodex || !string.IsNullOrWhiteSpace(o.TranscriptionModel),
                "SimpleAgent__TranscriptionModel must contain a model ID.")
            .Validate(o => o.TimeoutSeconds is >= 1 and <= OpenAiOptions.MAX_TIMEOUT_SECONDS,
                $"SimpleAgent__TimeoutSeconds must be between 1 and {OpenAiOptions.MAX_TIMEOUT_SECONDS}.")
            .ValidateOnStart();

        IConfiguration teamSettings = demo || codex is not null ? new ConfigurationBuilder().Build()
            : builder.Configuration.GetSection(TEAM_SECTION);
        builder.Services.AddOptions<TeamRoutingOptions>()
            .Bind(teamSettings)
            .Validate(options => options.IsValid, "Invalid specialist role, model or dedicated chat endpoint.")
            .ValidateOnStart();
        builder.Services.AddSingleton<ITeamRouter>(sp => new TeamRouter(
            sp.GetRequiredService<IOptions<TeamRoutingOptions>>(), sp.GetRequiredService<IOptions<OpenAiOptions>>(),
            sp.GetRequiredService<Microsoft.Extensions.AI.IChatClient>(),
            options => ResponsesClient.CreateProvider(sp.GetRequiredService<IModelConnection>().Http, options,
                sp.GetRequiredService<IResponseProgress>())));

        builder.Services.AddOptions<RunOptions>()
            .Bind(section)
            .Validate(o => o.IsValid, $"SimpleAgent__MaxTurns must be between 1 and {RunOptions.MAX_TURNS}. " +
                "SimpleAgent__MaxTokens and SimpleAgent__MaxExternalTools must be positive when supplied. " +
                "SimpleAgent__AutoCompactPercent must be between 0 and 100. " +
                "SimpleAgent__PlanContextTokens must be at least 8192. AgentPolicies requires valid permissions " +
                "and a positive MaxToolCalls when supplied.")
            .ValidateOnStart();

        if (mcpPath is not null)
        {
            RegisterMcp(builder, mcpPath);
        }

        builder.Logging.AddDebug();
        if (builder.Configuration[OTLP_ENDPOINT] is { Length: > 0 } address)
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var endpoint) ||
                (endpoint.Scheme != Uri.UriSchemeHttps && !(endpoint.Scheme == Uri.UriSchemeHttp
                    && endpoint.IsLoopback))
                || endpoint.UserInfo.Length != 0)
            {
                throw new ArgumentException("Use an HTTPS or loopback HTTP endpoint for OTLP.");
            }
            builder.Services.AddOpenTelemetry()
                .ConfigureResource(resource => resource.AddService("SimpleAgent"))
                .WithTracing(tracing => tracing.AddSource("SimpleAgent", "SimpleAgentPlanner", OPERATIONS)
                    .AddOtlpExporter(exporter => exporter.Endpoint = endpoint))
                .WithMetrics(metrics => metrics.AddMeter(OPERATIONS)
                    .AddOtlpExporter(exporter => exporter.Endpoint = endpoint));
        }
        builder.Services.AddSingleton<IModelConnection>(_ => new ModelConnection(transport()));
        builder.Services.AddSingleton<Microsoft.Extensions.AI.IChatClient>(sp =>
        {
            var settings = sp.GetRequiredService<IOptions<OpenAiOptions>>();
            if (codex is null)
            {
                return ResponsesClient.CreateProvider(sp.GetRequiredService<IModelConnection>().Http, settings,
                    sp.GetRequiredService<IResponseProgress>());
            }
            var provider = codex(sp);
            provider.Timeout = TimeSpan.FromSeconds(settings.Value.TimeoutSeconds);
            return provider;
        });
        builder.Services.AddSingleton<IModelClient>(sp => new ResponsesClient(
            sp.GetRequiredService<Microsoft.Extensions.AI.IChatClient>(),
            sp.GetRequiredService<IOptions<OpenAiOptions>>(),
            sp.GetRequiredService<IResponseProgress>(), timeProvider,
            sp.GetRequiredService<IMemoryStore>()));
        builder.Services.TryAddSingleton<IAttachmentLoader>(sp =>
            AttachmentLoaderFactory.Create(sp.GetServices<IAttachmentFormat>()));
        RegisterReaders(builder.Services);
        builder.Services.AddSingleton<IWebReader>(sp => WebAdapters.Reader(sp.GetRequiredService<IDownloadDecoder>()));
        builder.Services.AddSingleton<IOcrReader>(OcrReader.Create);
        builder.Services.AddSingleton<IEntityReader>(_ => WebAdapters.Entities());
        builder.Services.AddSingleton<ILocalFunctionDispatcher>(sp => new LocalFunctionDispatcher(
            sp.GetRequiredService<IWorksheetQueryReader>(), sp.GetService<IReportWriter>()));
        builder.Services.AddSingleton<ILocalTools>(sp =>
        {
            var reader = web && !demo ? sp.GetRequiredService<IWebReader>() : null;
            ITranscriptionClient transcription = codex is not null
                ? (ITranscriptionClient)sp.GetRequiredService<Microsoft.Extensions.AI.IChatClient>()
                : new TranscriptionClient(sp.GetRequiredService<IModelConnection>().Http,
                    sp.GetRequiredService<IOptions<OpenAiOptions>>(), sp.GetRequiredService<IResponseProgress>());
            return new LocalTools(sp.GetRequiredService<ILocalFunctionDispatcher>(), transcription, reader, reader,
                sp.GetRequiredService<IOcrReader>(), sp.GetRequiredService<IArchiveMemberReader>(),
                reader is null ? null : sp.GetRequiredService<IEntityReader>());
        });
        builder.Services.AddSingleton<IRunToolDispatcherFactory>(RunToolDispatcherFactory.Default);
        builder.Services.AddSingleton<IAgentRunner, AgentRunner>();
    }

    internal static IServiceCollection RegisterReaders(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IDownloadDecoder, DownloadDecoder>();
        services.TryAddSingleton<IArchiveMemberReader, ArchiveReader>();
        services.TryAddSingleton<IWorksheetQueryReader, SqliteWorksheetReader>();
        return services;
    }

    internal static ISubscriptionProvider CreateSubscription(Func<CodexChat> create,
        string? model = null, string? effort = null)
    {
        ArgumentNullException.ThrowIfNull(create);
        return new CodexProvider(Options.Create(new CodexOptions { CodexModel = model, CodexEffort = effort }), create);
    }

    /// <summary>Creates a separate desktop host for saved tasks without borrowing a chat session.</summary>
    /// <param name="progress">Receives protocol events independently of the conversation transcript.</param>
    public static IHost DesktopTasks(IResponseProgress progress) => DesktopTasks(progress, null);

    internal static IHost DesktopTasks(IResponseProgress progress, ISubscriptionProvider? codex)
    {
        var builder = CreateBuilder();
        Register(builder, false, true, null, () => new HttpClientHandler { AllowAutoRedirect = false },
            TimeProvider.System, codex is null ? null : _ => codex, codex?.Checkpoint == true);
        builder.Services.RemoveAll<IAgentRunner>();
        builder.Services.AddSingleton(progress);
        return builder.Build();
    }

    /// <summary>Registers offline task storage without resolving provider credentials.</summary>
    /// <param name="builder">The host supplying task limits.</param>
    public static void RegisterTasks(HostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddOptions<WorkOptions>().Bind(builder.Configuration.GetSection(TASK_SECTION))
            .Validate(options => options.IsValid, "Use positive task limits, up to 24 active hours and either " +
                "both token prices between zero and one million USD per million tokens or neither.")
            .ValidateOnStart();
        RegisterStorage(builder.Services);
    }

    internal static void WriteResearchReport(string path, IReadOnlyList<ReportParagraph> paragraphs) =>
        ResearchDocument.Write(path, paragraphs);

    internal static IAttachmentLoader StandaloneAttachments => AttachmentLoaderFactory.Default;

    internal static void RegisterSkills(IServiceCollection services) =>
        services.TryAddSingleton<SimpleAgent.Skills.ISkillLoader, SimpleAgent.Skills.LocalSkillLoader>();

    internal static IServiceCollection RegisterStorage(IServiceCollection services)
    {
        services.AddSingleton<IWorkDatabase, WorkDatabase>();
        services.AddSingleton<IWorkRepository, WorkRepository>();
        services.AddSingleton<IWorkLease, WorkLease>();
        services.AddSingleton<IWorkScheduler, WorkScheduler>();
        services.AddSingleton<IWorkDispatcher, WorkDispatcher>();
        services.TryAddSingleton<IWorkResultExporter, WorkResultExporter>();
        return services.AddSingleton<IWorkStore, WorkStore>();
    }

    /// <summary>Registers local note management independently of model credentials.</summary>
    /// <param name="builder">The host that supplies the optional profile.</param>
    public static void RegisterMemory(HostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddOptions<MemoryOptions>().Bind(builder.Configuration.GetSection(SECTION))
            .Validate(options => options.IsValid, "Use a valid memory profile. For semantic recall, supply a " +
                "loopback MemoryEmbeddingEndpoint ending in /, a MemoryEmbeddingModel and a MemoryMinSimilarity " +
                "greater than zero and at most one.")
            .ValidateOnStart();
        builder.Services.AddHttpClient(EMBEDDING_CLIENT)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false
            });
        builder.Services.AddKeyedSingleton(EMBEDDING_CLIENT, (sp, _) =>
        {
            var options = sp.GetRequiredService<IOptions<MemoryOptions>>().Value;
            var http = sp.GetRequiredService<IHttpClientFactory>().CreateClient(EMBEDDING_CLIENT);
            return LocalEmbeddings.Create(http, options.MemoryEmbeddingEndpoint!, options.MemoryEmbeddingModel!);
        });
        builder.Services.AddSingleton<ILibraryEmbeddings>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<MemoryOptions>>();
            var generator = options.Value.MemoryEmbeddingEndpoint is null ? null
                : sp.GetRequiredKeyedService<Microsoft.Extensions.AI.IEmbeddingGenerator<string,
                    Microsoft.Extensions.AI.Embedding<float>>>(EMBEDDING_CLIENT);
            return new LibraryEmbeddings(options, generator);
        });
        builder.Services.AddSingleton<ISemanticIndex>(sp =>
        {
            var generator = sp.GetRequiredKeyedService<Microsoft.Extensions.AI.IEmbeddingGenerator<string,
                Microsoft.Extensions.AI.Embedding<float>>>(EMBEDDING_CLIENT);
            return new SemanticIndex(sp.GetRequiredService<IOptions<MemoryOptions>>(), generator);
        });
        builder.Services.AddSingleton<IMemoryWorkspace>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<MemoryOptions>>();
            return options.Value.MemoryEmbeddingEndpoint is null
                ? new MemoryStore(options) : new MemoryStore(options, sp.GetRequiredService<ISemanticIndex>());
        });
        builder.Services.AddSingleton<IMemoryStore>(sp => sp.GetRequiredService<IMemoryWorkspace>());
    }

    /// <summary>Registers a stateless reviewer on the host's shared chat connection.</summary>
    /// <param name="services">The host service collection.</param>
    public static void RegisterReview(IServiceCollection services) => RegisterReview(services, null);

    private static void RegisterReview(IServiceCollection services, Func<string, string, bool>? validateWidgets) =>
        services.AddSingleton<IReviewAgent>(sp => new ReviewAgent(
            new PlanningChatClient(sp.GetRequiredService<Microsoft.Extensions.AI.IChatClient>(),
                sp.GetRequiredService<IOptions<OpenAiOptions>>()), new ReviewFormat(validateWidgets)));

    /// <summary>Builds a host for a desktop conversation with a single progress sink.</summary>
    /// <param name="observer">Receives lifecycle notifications.</param>
    /// <param name="progress">Receives provider events.</param>
    public static IHost Desktop(IRunObserver observer, IResponseProgress progress) =>
        Desktop(observer, progress, null);

    /// <summary>Builds a desktop host that also verifies reviewed widget payloads.</summary>
    /// <param name="observer">Receives lifecycle notifications.</param>
    /// <param name="progress">Receives provider events.</param>
    /// <param name="validateWidgets">Checks a candidate answer for the current question.</param>
    public static IHost Desktop(IRunObserver observer, IResponseProgress progress,
        Func<string, string, bool>? validateWidgets)
    {
        return Desktop(observer, progress, validateWidgets, null);
    }

    internal static ProviderIdentity DesktopApiIdentity(IHost host) =>
        host.Services.GetRequiredService<IOptions<ProviderIdentity>>().Value;

    internal static int EstimateTextTokens(string text) => ResearchWindow.EstimateTokens(text);

    internal static int? DesktopWindow(IHost host) =>
        host.Services.GetRequiredService<IOptions<RunOptions>>().Value.ResearchContextTokens;

    internal static int DesktopCompaction(IHost host) =>
        host.Services.GetRequiredService<IOptions<RunOptions>>().Value.AutoCompactPercent;

    internal static int DesktopTurnLimit(IHost host) =>
        host.Services.GetRequiredService<IOptions<RunOptions>>().Value.MaxTurns;

    internal static IHost Desktop(IRunObserver observer, IResponseProgress progress,
        Func<string, string, bool>? validateWidgets, ISubscriptionProvider? codex,
        Action<IServiceCollection>? configure = null)
    {
        var builder = CreateBuilder();
        configure?.Invoke(builder.Services);
        // Reading local history must also work offline, before credential validation at host startup.
        builder.Services.TryAddSingleton(_ => Options.Create(ProviderIdentity.Api(
            builder.Configuration.GetSection(SECTION).Get<OpenAiOptions>() ?? new OpenAiOptions())));
        Register(builder, false, true, null, () => new HttpClientHandler { AllowAutoRedirect = false },
            TimeProvider.System, codex is null ? null : _ => codex, codex?.Checkpoint == true);
        RegisterReview(builder.Services, validateWidgets);
        builder.Services.AddSingleton(observer);
        builder.Services.AddSingleton(progress);
        return builder.Build();
    }

    /// <summary>Reads and validates a new MCP connection independently of model credentials.</summary>
    /// <param name="path">Path to the selected MCP settings.</param>
    /// <param name="token">Cancels discovery.</param>
    public static async Task<IMcpSession> ConnectAsync(string path, CancellationToken token)
    {
        var builder = CreateBuilder();
        RegisterMcp(builder, path);
        using var host = builder.Build();
        return await ConnectAsync(host.Services, token);
    }

    /// <summary>Opens the configured servers for this invocation.</summary>
    /// <param name="services">The configured host services.</param>
    /// <param name="token">Cancels discovery.</param>
    public static async Task<IMcpSession> ConnectAsync(IServiceProvider services, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(services);
        return await McpToolSession.OpenAsync(services.GetRequiredService<IOptions<McpOptions>>(), token);
    }

    /// <summary>Loads one bounded local attachment.</summary>
    /// <param name="path">Path selected by the user.</param>
    /// <param name="token">Cancels local reads.</param>
    public static Task<Attachment> LoadAttachmentAsync(string path, CancellationToken token) =>
        AttachmentReader.LoadAsync(path, token);

    private static HostApplicationBuilder CreateBuilder()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.Sources.Add(new EnvironmentVariablesConfigurationSource());
        return builder;
    }

    private static Dictionary<string, McpServerOptions?>? TaskServers(string path, IConfiguration configuration) =>
        ReadMcpOptions(path).Servers?.ToDictionary(entry => entry.Key, entry =>
            entry.Value is { } server ? server with
            {
                Env = ExpandMcpVariables(server.Env, configuration),
                Headers = ExpandMcpVariables(server.Headers, configuration)
            } : null);

    private static void RegisterMcp(HostApplicationBuilder builder, string configPath)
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
            .Validate(options => options.IsValid,
                "Each MCP server must specify either a command with optional args and env, " +
                "or an HTTPS/loopback HTTP URL with optional headers.")
            .ValidateOnStart();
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or NotSupportedException or ArgumentException)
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

    private const string TASK_MCP_CONFIG = "McpConfig";
    private const string EMBEDDING_CLIENT = "memory-embeddings";
    internal const string SECTION = "SimpleAgent";
    private const string TEAM_SECTION = SECTION + ":Team";
    private const string TASK_SECTION = SECTION + ":Tasks";
    private const string OTLP_ENDPOINT = "OTEL_EXPORTER_OTLP_ENDPOINT";
    internal const string OPERATIONS = "SimpleAgent.Operations";
    internal const string API_KEY_VARIABLE = "OPENAI_API_KEY";
    private static readonly JsonSerializerOptions _mcpJson = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private static readonly Regex _mcpVariable = new(@"\$\{(?<name>[A-Za-z_][A-Za-z0-9_]*)\}",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
}
