using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.Mcp;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using SimpleAgent.OpenAI;
using SimpleAgent.Skills;

namespace SealBot;

/// <summary>Connects one desktop conversation to the shared agent and MCP sessions.</summary>
internal sealed class ChatSession : IChatSession, IRunObserver, IResponseProgress, IResponseDiagnostics,
    IUserClarification, IToolApproval, IContextObserver
{
    /// <inheritdoc/>
    public void ContextMeasured(ContextBudget budget) => _feedback.ContextMeasured(budget);

    /// <inheritdoc/>
    public async Task<bool> ApproveAsync(FunctionCall call, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(call);
        string args = System.Text.Json.JsonSerializer.Serialize(call.Arguments);
        var prompt = $"Allow tool {call.Name} with arguments {args}? Type yes to allow once.";
        string reply = await _feedback.AskAsync(prompt, token);
        return string.Equals(reply.Trim(), "yes", StringComparison.OrdinalIgnoreCase);
    }

    internal ChatSession(IChatFeedback feedback, IDesktopInputLoader inputs)
        : this(feedback, inputs, AgentHost.ConnectAsync) { }

    internal ChatSession(IChatFeedback feedback, IDesktopInputLoader inputs,
        Func<string, CancellationToken, Task<IMcpSession>> connect,
        Action<IServiceCollection>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(feedback);
        ArgumentNullException.ThrowIfNull(connect);
        ArgumentNullException.ThrowIfNull(inputs);
        Inputs = inputs;
        _feedback = feedback;
        _connections = new ChatConnections(feedback, connect);
        _configure = configure;
    }

    public IDesktopInputLoader Inputs { get; }
    public IAttachmentLoader Attachments => CurrentHost.Services.GetRequiredService<IAttachmentLoader>();

    /// <inheritdoc/>
    public ISkillLoader Skills => CurrentHost.Services.GetRequiredService<ISkillLoader>();

    public ILibraryEmbeddings Embeddings => CurrentHost.Services.GetRequiredService<ILibraryEmbeddings>();

    public IMemoryWorkspace Memory => ApiHost.Services.GetRequiredService<IMemoryWorkspace>();

    public ISubscriptionProvider? Subscription { get; set; }

    private IHost CurrentHost => Subscription is null ? ApiHost : _subscriptionHost ??= CreateHost(Subscription);

    private IHost ApiHost => _host ??= CreateHost(null);

    private IHost CreateHost(ISubscriptionProvider? provider) =>
        AgentHost.Desktop(this, this, Answers.AnswerView.ValidateReview, provider, _configure);

    public ProviderIdentity ApiIdentity => AgentHost.DesktopApiIdentity(ApiHost);
    public string? ProjectMemory { get; set; }

    public LibraryReport? Retrieval { get; private set; }

    public ImmutableArray<KnowledgePassage> LibraryPassages { get; private set; } = [];

    public ImmutableArray<string> Sources { get; private set; } = [];

    /// <inheritdoc/>
    public void BeginLocalChat(string? context)
    {
        ClearContext();
        _local = true;
        _restored = context;
    }

    public ImmutableArray<ChatFile> LocalFiles { get; set; } = [];
    public bool RetainFiles { get; set; }
    public int? ContextWindow => AgentHost.DesktopWindow(CurrentHost);
    public int AutoCompactPercent => AgentHost.DesktopCompaction(CurrentHost);

    /// <inheritdoc/>
    public void ReplaceContext(string reference)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);
        _restored = reference;
        _previous = null;
        _previousReview = null;
        _fresh = true;
    }

    public ChatLibrary? Library { get; set; }

    public ResearchMode Mode { get; set; }

    /// <inheritdoc/>
    public void RouteSelected(ResearchMode mode, string reason) =>
        Detail("Research mode", $"{mode} · {reason}");

    public IReadOnlyDictionary<string, ImmutableArray<string>>? Servers => _connections.Current?.ServerTools;

    /// <inheritdoc/>
    public void ResetConversation()
    {
        if (!_local)
        {
            CurrentHost.Services.GetRequiredService<IConversationStore>().Reset();
        }
        _local = false;
        ClearContext();
        Subscription?.ResetAccount();
    }

    private void ClearContext()
    {
        _previous = null;
        _fresh = true;
        _restored = null;
        Sources = [];
        LibraryPassages = [];
        Retrieval = null;
        _previousReview = null;
        _files = [];
        LocalFiles = [];
        _usage = new RunUsage();
    }

    /// <inheritdoc/>
    public Task ConnectAsync(string path, CancellationToken token) => _connections.ConnectAsync(path, token);

    /// <inheritdoc/>
    public async Task<string> SendAsync(string text, IReadOnlyList<string> paths, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(paths);
        var selected = paths.ToArray();
        _usage = new RunUsage();
        var host = CurrentHost;
        if (!_startedHosts.Contains(host))
        {
            await host.StartAsync(token);
            _startedHosts.Add(host);
        }
        if (Subscription is not null)
        {
            host.Services.GetRequiredService<IMemoryWorkspace>().SelectProfile(Memory.ActiveProfile);
            Trace("ChatGPT", $"Model: {Subscription.Model ?? "Codex default"} · " +
                $"Reasoning: {Subscription.Effort ?? "default"}");
        }
        int turnLimit = AgentHost.DesktopTurnLimit(host);
        Trace("Run configuration", $"Turn limit: {turnLimit}\nConnected MCP servers: {Servers?.Count ?? 0}");
        var snapshots = selected.Length == 0 ? LocalFiles : RetainFiles
            ? await Inputs.CaptureAsync(selected, token) : [];
        IReadOnlyList<Attachment> current = _files;
        if (selected.Length != 0 || current.Count == 0 && !snapshots.IsEmpty)
        {
            List<Attachment> files = [];
            foreach (var snapshot in snapshots)
            {
                files.Add(await Inputs.DecodeAsync(snapshot, Attachments, token));
                Detail("File", snapshot.Name);
            }
            if (snapshots.IsEmpty)
            {
                foreach (string path in selected)
                {
                    token.ThrowIfCancellationRequested();
                    files.Add(await Attachments.LoadAsync(path, token));
                    Detail("File", Path.GetFileName(path));
                }
            }
            current = files;
        }

        var store = _local ? null : host.Services.GetRequiredService<IConversationStore>();
        AgentTask task;
        LibraryRetrieval? retrieval = null;
        var connection = _connections.Current;
        if (Library is { Index: { } index } indexed)
        {
            var resultSet = await index.SearchAsync(text, Attachments, Embeddings, ContextWindow, null, token);
            task = await resultSet.CreateTaskAsync(text, current, _previous, Attachments, token);
            retrieval = new LibraryRetrieval(index, Attachments, Embeddings, ContextWindow, connection);
            retrieval.Seed(resultSet.Matches);
            task = task.WithLibrarySearch();
            Library = indexed with { Summary = resultSet.Summary };
            Detail("Library index", $"{resultSet.Summary.Files} documents · {resultSet.Summary.Updated} updated");
        }
        else
        {
            task = Library is { } library
                ? library.CreateTask(text, current, _previous, token)
                : AgentTask.ForChat(text, current, _previous ?? (_fresh ? null : store?.Load()));
        }
        if (Library is { } active)
        {
            Detail("Library", $"{active.Entry.Name} · {task.Passages.Length} matching passages");
            if (active.Entry.Skill is { } skill)
            {
                string directory = Path.GetDirectoryName(skill)!;
                var client = host.Services.GetRequiredService<Microsoft.Extensions.AI.IChatClient>();
                var skills = host.Services.GetRequiredService<ISkillLoader>();
                task = task.WithSkill(await skills.ResolveAsync(directory, active.Preview!, client, token));
                Detail("Skill", Path.GetFileName(directory));
            }
        }
        if (ProjectMemory is { } memory)
        {
            task = task.WithProjectMemory(memory);
        }
        if (_restored is not null)
        {
            task = task.WithRestoredChat(_restored);
        }
        if (_previousReview is not null)
        {
            task = task.WithPreviousReview(_previousReview);
        }
        Trace("Attachments", task.Files.IsEmpty ? "No files in context." :
            string.Join("\n", task.Files.Select((file, index) => $"{index + 1}. {file.Name}")));
        if (connection is not null)
        {
            task = task.WithExternalTools(connection.Definitions);
        }

        if (Mode == ResearchMode.Team && connection is not null)
        {
            throw new InvalidOperationException("Disconnect MCP tools before using Team mode.");
        }
        var result = await host.Services.GetRequiredService<IAgentRunner>()
            .RunAsync(task.WithMode(Mode), token, (IExternalTools?)retrieval ?? connection, this);
        token.ThrowIfCancellationRequested();
        if (Library is null)
        {
            store?.Save(result.ResearchResponse);
        }
        _previousReview = result.Answer != result.ResearchAnswer ? result.Answer : null;
        if (_previousReview is not null)
        {
            Detail("Review", "The next question will include the displayed answer.");
        }
        Retrieval = null;
        LibraryPassages = retrieval?.Passages ?? task.Passages;
        if (retrieval is not null)
        {
            var citations = LibraryCitation.Inspect(result.Answer, LibraryPassages);
            Retrieval = LibraryReport.Create(retrieval, result.Executions, citations);
            Detail("Library citations", Retrieval.Summary);
        }
        Sources =
        [
            .. result.Sources.Select(source => $"{source.Title} · {source.Url}"),
            .. LibraryPassages.Select(passage => $"Library · {passage.Document} · {passage.Location}")
        ];
        _restored = null;
        _fresh = false;
        _previous = result.ResearchResponse;
        _files = current;
        LocalFiles = snapshots;
        foreach (var source in result.Sources)
        {
            Detail(source.Title, source.Url);
        }
        Trace("Run totals", $"{result.Turns} model turns · {result.Executions.Length} tool calls · " +
            $"{result.Tokens?.ToString() ?? "unreported"} tokens · {result.Sources.Length} sources");

        return result.Answer;
    }

    /// <inheritdoc/>
    public async Task<ToolExecution> AskAsync(FunctionCall call, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(call);
        string? question = InteractionText.ReadQuestion(call.Arguments);
        if (question is null)
        {
            return ToolExecution.Failed(call, "Expected one short clarification question.");
        }

        string reply = await _feedback.AskAsync(question, token);
        return ToolExecution.FromClarification(call, reply);
    }

    /// <inheritdoc/>
    public void Detail(string name, string detail) => _feedback.Report(name, detail, detail);

    /// <inheritdoc/>
    public void Trace(string name, string description) => _feedback.Report(name, null, description);

    /// <inheritdoc/>
    public void ModelStarted(int turn)
    {
        _modelTimer.Restart();
        Detail("Model", $"Turn {turn}");
    }

    /// <inheritdoc/>
    public void ModelFinished(ModelTurn response)
    {
        ArgumentNullException.ThrowIfNull(response);
        _usage.Include(response.Tokens);
        if (response.Review is { } review)
        {
            string outcome = ReviewSummary.Describe(review);
            _feedback.Report("Review", outcome, $"{outcome} · {review.Reason}");
        }
        string summary = response.Calls.IsEmpty ? "Complete" : $"Tool calls: {response.Calls.Length}";
        _feedback.Report("Model response", summary,
            $"{response.Id.Value} · {_modelTimer.Elapsed.TotalMilliseconds:N0} ms\n" +
            $"{summary} · {response.Sources.Length} citations\n" +
            $"Responses tokens this turn: {response.Tokens?.ToString("N0") ?? "unreported"} · " +
            $"run to date: {_usage.Tokens?.ToString("N0") ?? "unreported"}");
    }

    /// <inheritdoc/>
    public void ToolStarted(FunctionCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        _toolTimer.Restart();
        bool external = _connections.Current?.Definitions.Any(tool => tool.Name == call.Name) == true;
        _feedback.Report(call.Name, Preview(call.Arguments), $"{(external ? "MCP" : "Local")} call {call.Id.Value}\n" +
            $"Arguments\n{call.Arguments}");
    }

    /// <inheritdoc/>
    public void ToolFinished(ToolExecution result)
    {
        ArgumentNullException.ThrowIfNull(result);
        string output = result.Call.Name == ToolNames.ASK_USER && result.Error is null
            ? "Clarification received" : result.Error ?? result.Output;
        string status = result.Error is null ? "Completed" : "Failed";
        string image = result.Image is { } preview
            ? $"\nJPEG preview: {preview.Width} × {preview.Height} · {preview.Jpeg.Length:N0} bytes" : string.Empty;
        _feedback.Report(result.Call.Name, Preview(output), $"{status} · {result.Call.Id.Value} · " +
            $"{_toolTimer.Elapsed.TotalMilliseconds:N0} ms\n{output}{image}");
    }

    /// <inheritdoc/>
    public void CheckpointObserved(TaskCheckpoint checkpoint, int remainingTurns)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        _feedback.Report(checkpoint.Requirement, checkpoint.Evidence,
            $"{(checkpoint.Verified ? "Verified" : "Retry")} · {remainingTurns} turns remaining\n" +
            $"Source: {checkpoint.Source}\n{checkpoint.Evidence}");
    }

    private static string Preview(string value) =>
        value.Length <= MAX_PREVIEW_LENGTH ? value : value[..MAX_PREVIEW_LENGTH] + "…";

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await _connections.DisposeAsync();
        }
        finally
        {
            ClearContext();
            using var api = _host;
            using var subscription = _subscriptionHost;
            _host = _subscriptionHost = null;
            foreach (var host in _startedHosts)
            {
                await host.StopAsync();
            }
            _startedHosts.Clear();
        }
    }
    private const int MAX_PREVIEW_LENGTH = 600;
    private readonly IChatFeedback _feedback;
    private readonly Action<IServiceCollection>? _configure;
    private readonly ChatConnections _connections;
    private readonly Stopwatch _modelTimer = new();
    private readonly Stopwatch _toolTimer = new();
    private bool _fresh;
    private bool _local;
    private string? _restored;
    private ResponseId? _previous;
    private string? _previousReview;
    private RunUsage _usage = new();
    private IReadOnlyList<Attachment> _files = [];
    private IHost? _host;
    private IHost? _subscriptionHost;
    private readonly HashSet<IHost> _startedHosts = [];
}
