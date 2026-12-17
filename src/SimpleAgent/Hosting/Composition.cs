using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Demo;
using SimpleAgent.Durability;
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

    internal static IHost Build(Command command, IConfigurationSource settings,
        Action<IServiceCollection>? configure = null, Func<CodexChat>? createChat = null)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.Sources.Add(settings);
        bool plain = command.Plain || Console.IsOutputRedirected
            || builder.Configuration[NO_COLOR_VARIABLE] is not null;
        builder.Services.AddSingleton(AnsiConsole.Create(new AnsiConsoleSettings
        {
            // A CI profile can enable ANSI styles even when the caller explicitly requests plain text.
            Enrichment = new ProfileEnrichment { UseDefaultEnrichers = !plain },
            Ansi = plain ? AnsiSupport.No : AnsiSupport.Detect,
            Interactive = plain ? InteractionSupport.No : InteractionSupport.Detect,
            ColorSystem = plain ? ColorSystemSupport.NoColors : ColorSystemSupport.Detect
        }));
        builder.Services.PostConfigure<MemoryOptions>(settings => settings.MemoryProfile = command.MemoryProfile);
        if (command.Work is { Live: false })
        {
            AgentHost.RegisterTasks(builder);
            configure?.Invoke(builder.Services);
            return builder.Build();
        }
        if (command.Memory is not null)
        {
            AgentHost.RegisterMemory(builder);
            return builder.Build();
        }
        if (command.ReplayPath is not null || command.Comparison.HasValue)
        {
            builder.Services.AddSingleton<ITracePlayback, TraceDisplay>();
            return builder.Build();
        }

        bool checkpoint = command.Checkpoint is not null;
        if (command.Subscription)
        {
            builder.Services.AddOptions<CodexOptions>().Bind(builder.Configuration.GetSection(AgentHost.SECTION))
                .Validate(o => o.CodexModel is null || !string.IsNullOrWhiteSpace(o.CodexModel),
                    "SimpleAgent__CodexModel must contain a model ID when supplied.")
                .Validate(o => o.CodexEffort is null || !string.IsNullOrWhiteSpace(o.CodexEffort),
                    "SimpleAgent__CodexEffort must contain a reasoning effort when supplied.")
                .ValidateOnStart();
        }
        ISubscriptionProvider CreateCodex(IServiceProvider services) =>
            new CodexProvider(services.GetRequiredService<IOptions<CodexOptions>>(), createChat)
            {
                Checkpoint = checkpoint,
                RequestLimit = command.Evaluation?.MaxRequests
            };

        AgentHost.Register(builder, command.Demo, command.Web, command.McpConfigPath, () =>
        {
            HttpMessageHandler handler = command.Demo ? new ReplayHandler(!plain) :
                new HttpClientHandler { AllowAutoRedirect = false };
            if (command.Evaluation is { } evaluation)
            {
                handler = new EvaluationBudget(evaluation.MaxRequests, handler);
            }

            return handler;
        }, TimeProvider.System, command.Subscription ? CreateCodex : null, checkpoint);
        builder.Services.PostConfigure<RunOptions>(settings =>
        {
            if (command.Work is null)
            {
                settings.UseWorkflow = command.Workflow;
            }
            if (command.SkillDirectory is { } directory)
            {
                settings.SelectSkill(directory);
            }
        });
        builder.Services.PostConfigure<SessionOptions>(settings => settings.SessionName = command.SessionName);
        if (command.Checkpoint is { } name)
        {
            builder.Services.AddOptions<JournalOptions>().Configure(settings =>
            {
                settings.Name = name;
                settings.Resume = command.Resume;
                settings.PauseAfter = command.PauseAfter;
                settings.Report = command.Report?.FullPath;
                settings.Clarify = command.Clarify;
                settings.McpConfig = command.McpConfigPath;
            }).Validate(settings => settings.IsValid,
                "Use 1–64 ASCII letters, digits, hyphens or underscores for checkpoints.")
                .ValidateOnStart();
            builder.Services.AddOptions<OpenAiOptions>().Validate(o => o.ChatEndpoint is null,
                "Checkpointed research requires Responses or Codex.").ValidateOnStart();
            builder.Services.AddSingleton<IRunJournal, FileRunJournal>();
        }
        if (command.Report is { } report)
        {
            builder.Services.AddSingleton<IReportWriter>(_ => new MarkdownReportWriter(report));
        }

        builder.Services.AddSingleton<ITraceRenderer, TraceDisplay>();
        builder.Services.AddSingleton<IRunTrace, RunTrace>();
        if (command.Evaluation?.Report is not null)
        {
            builder.Services.AddSingleton<IEvaluationObserver>(sp =>
                new EvaluationObserver(sp.GetRequiredService<IRunTrace>()));
            builder.Services.AddSingleton<IRunObserver>(sp => sp.GetRequiredService<IEvaluationObserver>());
        }
        else
        {
            builder.Services.AddSingleton<IRunObserver>(sp => sp.GetRequiredService<IRunTrace>());
        }

        builder.Services.AddSingleton<IResponseProgress>(sp => sp.GetRequiredService<IRunTrace>());
        if (command.Work?.Action == "worker")
        {
            builder.Services.AddSingleton<IScheduleObserver>(_ =>
                new ConsoleScheduleObserver(Console.Out, Console.Error));
            builder.Services.AddHostedService(sp => new ScheduleWorker(sp.GetRequiredService<IWorkStore>(),
                sp.GetRequiredService<IWorkEngine>(), sp.GetRequiredService<ILogger<ScheduleWorker>>(),
                TimeProvider.System,
                sp.GetRequiredService<IScheduleObserver>()));
        }
        if (command.Clarify)
        {
            builder.Services.AddSingleton<IUserClarification>(_ =>
                new ConsoleClarification(Console.In, Console.Error, command.Checkpoint is not null));
        }

        builder.Services.AddSingleton<ITaskSession, ConsoleSession>();
        if (command.Team)
        {
            builder.Services.AddOptions<RunOptions>()
                .Validate(settings => settings.MaxTurns >= ReviewAgent.MIN_TURNS && !settings.UseWorkflow,
                    "Team review needs at least two turns without a workflow.").ValidateOnStart();
        }
        if (command.Team || command.Auto)
        {
            AgentHost.RegisterReview(builder.Services);
        }
        if (command.Plan)
        {
            builder.Services.AddTransient<IPlanRunner>(sp => new PlanRunner(
                new PlanningChatClient(sp.GetRequiredService<Microsoft.Extensions.AI.IChatClient>(),
                    sp.GetRequiredService<IOptions<OpenAiOptions>>()),
                sp.GetRequiredService<IOptions<RunOptions>>(), sp.GetRequiredService<IAgentSessionStore>(),
                sp.GetRequiredService<SimpleAgent.Skills.ISkillLoader>()));
        }
        configure?.Invoke(builder.Services);
        return builder.Build();
    }

    private const string NO_COLOR_VARIABLE = "NO_COLOR";
}
