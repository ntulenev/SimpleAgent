using System.ComponentModel;
using System.IO;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;

namespace SealBot;

/// <summary>Coordinates one desktop conversation and its commands on the caller's synchronization context.</summary>
internal sealed class ConversationViewModel : INotifyPropertyChanged, IChatFeedback, IAsyncDisposable
{
    internal ConversationViewModel(Func<IChatFeedback, IChatSession> createSession, IDesktopActions desktop,
        SynchronizationContext context, string? settingsFolder = null, Func<CodexChat>? createChat = null)
    {
        ArgumentNullException.ThrowIfNull(createSession);
        ArgumentNullException.ThrowIfNull(desktop);
        ArgumentNullException.ThrowIfNull(context);
        _desktop = desktop;
        _context = context;
        _session = createSession(this);
        _subscription = new SubscriptionState(_session, settingsFolder, createChat, () => _closing, Refresh,
            () => Transcript.Message("SealBot",
                "Could not save your preferences. Changes apply to this session only."));
        Send = new ChatCommand(_ => SubmitAsync(), () => !_subscription.Restoring
            && !ReadOnly && !string.IsNullOrWhiteSpace(Draft));
        Stop = new ChatCommand(_ => Cancel(), () => Busy && !_state.Stopping && !_closing);
        NewChat = new ChatCommand(_ => Reset(), () => Idle);
        ManageTasks = new ChatCommand(_ => TasksRequested?.Invoke(), () => !_closing);
        ManageLibrary = new ChatCommand(_ => OpenLibrary(), () => Idle);
        ManageMemory = new ChatCommand(_ => OpenMemory(), () => Idle);
        Attach = new ChatCommand(_ => PickFiles(), () => Idle);
        RemoveFile = new ChatCommand(Remove, () => Idle);
        UseExample = new ChatCommand(UsePrompt, () => ShowExamples);
        Connect = new ChatCommand(_ => ConnectAsync(), () => Idle);
        ToggleConnections = new ChatCommand(_ => ConnectionsOpen = !ConnectionsOpen, () => !_closing);
        SwitchTheme = new ChatCommand(_ =>
        {
            _desktop.ToggleTheme();
            Notify(nameof(Dark));
            Notify(nameof(ThemeAction));
        }, () => !_closing);
        OpenProviders = new ChatCommand(_ => ProvidersRequested?.Invoke(), () => Idle);
        OpenModels = new ChatCommand(_ => ModelsRequested?.Invoke(), () => Idle && !ApiMode && Models.Count > 0);
        OpenEfforts = new ChatCommand(_ => EffortsRequested?.Invoke(), () => Idle && !ApiMode && Model is not null);
        ReloadLimits = new ChatCommand(_ => RefreshLimits(), () => Idle && !ApiMode && Account is not null && !Loading);
        SelectProvider = new ChatCommand(value => RequestSwitch(value is "ApiChoice"), () => Idle);
        ManageAccount = new ChatCommand(_ => RequestAccountAsync(), () => Idle);
        _state.PropertyChanged += (_, _) => Refresh();
        Transcript.PropertyChanged += (_, _) => UpdateLayout();
        LoadServers();
        try
        {
            _memoryProfile = _session.Memory.ActiveProfile;
        }
        catch (Exception ex) when (IsMemoryError(ex))
        {
            ReportMemoryError();
        }
    }

    /// <inheritdoc/>
    public void Report(string label, string? summary, string trace) =>
        _context.Send(_ => Transcript.Detail(label, summary, trace), null);

    /// <inheritdoc/>
    public Task<string> AskAsync(string question, CancellationToken token)
    {
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _context.Send(_ =>
        {
            token.ThrowIfCancellationRequested();
            _state.RequestReply(pending);
            Transcript.Message("SealBot · Clarification", question);
            ConnectionsOpen = false;
            FocusRequested?.Invoke(false);
        }, null);
        return pending.Task.WaitAsync(token);
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => new(_shutdown ??= ShutdownAsync());

    private async Task ShutdownAsync()
    {
        _closing = true;
        Refresh();
        try
        {
            if (_running is { } running)
            {
                try
                {
                    _state.Cancel();
                }
                finally
                {
                    // A cancellation callback may throw after signalling the active request.
                    await running.Task;
                }
            }
        }
        finally
        {
            _subscription.Cancel();
            await _session.DisposeAsync();
        }
    }

    internal Task RestoreProviderAsync() => _subscription.RestoreProviderAsync(Idle);

    internal Task<ISubscriptionProvider?> TaskProviderAsync() => _subscription.TaskProviderAsync();

    internal void RefreshLimits() => _subscription.RefreshLimits();

    internal void ApplyModels(IReadOnlyList<ChatModel> models) => _subscription.ApplyModels(models);

    internal void ChooseModel(ChatModel model, string? effort = null)
    {
        if (Idle)
        {
            _subscription.ChooseModel(model, effort);
        }
    }

    private void RequestSwitch(bool api)
    {
        CloseMenuRequested?.Invoke();
        if (ApiMode != api && ((!Transcript.HasContent && Files.Count == 0) ||
            ConfirmSwitch?.Invoke() == true))
        {
            SwitchProvider(api);
        }
    }

    private async Task RequestAccountAsync()
    {
        if (Account is null)
        {
            RequestSwitch(false);
        }
        else
        {
            CloseMenuRequested?.Invoke();
            if (ConfirmLogout?.Invoke() != true)
            {
                return;
            }
        }
        await ChangeAccountAsync();
    }

    internal bool SwitchProvider(bool api)
    {
        if (!Idle || api == ApiMode)
        {
            return false;
        }

        string draft = Draft;
        if (Transcript.HasContent)
        {
            if (!Reset())
            {
                return false;
            }
        }
        else
        {
            ClearView();
        }
        Draft = draft;
        _subscription.Switch(api);
        return true;
    }

    internal Task ChangeAccountAsync()
    {
        if (!Idle || (ApiMode && Account is null))
        {
            return Task.CompletedTask;
        }

        return RunAsync(token => _subscription.ChangeAccountAsync(() => Reset(), token));
    }

    private void UsePrompt(object? prompt)
    {
        if (prompt is string text)
        {
            Draft = text;
            FocusRequested?.Invoke(true);
        }
    }

    private void OpenLibrary()
    {
        ConnectionsOpen = false;
        LibraryRequested?.Invoke(CreateLibraryEditor(Libraries));
    }

    internal ILibraryCatalog Libraries => _desktop.Libraries;

    internal LibraryViewModel CreateLibraryEditor(ILibraryCatalog catalog) =>
        new(catalog, _session.Skills, _session.Library?.Entry.Name, ApplyLibrary);

    private bool ApplyLibrary(ChatLibrary? library)
    {
        if (!Idle || !Reset())
        {
            return false;
        }
        _session.Library = library;
        Notify(nameof(LibraryLabel));
        Notify(nameof(LibraryHint));
        Notify(nameof(LibraryActive));
        return true;
    }

    private void OpenMemory()
    {
        try
        {
            ConnectionsOpen = false;
            MemoryRequested?.Invoke(new MemoryViewModel(_session.Memory, Reset));
            _memoryProfile = _session.Memory.ActiveProfile;
            Notify(nameof(MemoryHint));
            Notify(nameof(MemoryEnabled));
        }
        catch (Exception ex) when (IsMemoryError(ex))
        {
            ReportMemoryError();
        }
    }

    private static bool IsMemoryError(Exception error) => error is IOException or UnauthorizedAccessException
        or Microsoft.Extensions.Options.OptionsValidationException or InvalidOperationException;

    private void ReportMemoryError() =>
        Transcript.Message("SealBot", "Cannot open local memory. Check settings and file access.", MessageKind.Error);

    private bool Reset()
    {
        try
        {
            _session.ResetConversation();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or Microsoft.Extensions.Options.OptionsValidationException)
        {
            Transcript.Message("SealBot", "Could not clear the saved conversation. Check session settings and access.",
                MessageKind.Error);
            return false;
        }
        ClearView();
        return true;
    }

    private void ClearView()
    {
        Transcript.Clear();
        _state.ClearFiles();
        UpdateFiles();
        ConnectionsOpen = false;
        Draft = string.Empty;
        DraftReset?.Invoke();
        FocusRequested?.Invoke(false);
    }

    private void PickFiles()
    {
        _state.Attach(_desktop.PickFiles());
        UpdateFiles();
        FocusRequested?.Invoke(false);
    }

    private void Remove(object? value)
    {
        if (value is AttachmentChip file)
        {
            _state.Remove(file.Path);
            UpdateFiles();
            FocusRequested?.Invoke(false);
        }
    }

    private void UpdateFiles()
    {
        Files = _state.Paths.Select(path => new AttachmentChip(path)).ToArray();
        Notify(nameof(Files));
        UpdateLayout();
    }

    private void LoadServers()
    {
        Servers = _session.Servers?.Select(pair => new ServerInfo(pair.Key,
            pair.Value.Length == 0 ? "No tools available" : string.Join("\n", pair.Value))).ToArray() ?? [];
        Notify(nameof(Servers));
        Notify(nameof(ServerCount));
        Notify(nameof(NoServers));
    }

    private async Task ConnectAsync()
    {
        if (_desktop.PickConfiguration() is not { } path || !Idle)
        {
            return;
        }

        ConnectionsOpen = false;
        _state.PrepareConnection();
        await RunAsync(async token =>
        {
            await Task.Run(() => _session.ConnectAsync(path, token), token);
            ConnectionsOpen = true;
        });
    }

    private async Task SubmitAsync()
    {
        var text = Draft.Trim();
        if (_state.TryReply(text))
        {
            Transcript.Message("You", text, MessageKind.User);
            Draft = string.Empty;
            return;
        }

        string[] paths = [.. _state.Paths];
        var names = string.Join(" · ", paths.Select(Path.GetFileName));
        Transcript.Message("You", names.Length == 0 ? text : text + "\n\n📎 " + names, MessageKind.User);
        Draft = string.Empty;
        _state.ClearFiles();
        UpdateFiles();
        await RunAsync(async token =>
        {
            if (ApiMode)
            {
                ApiVerified = false;
            }
            else
            {
                await _subscription.PrepareSubscriptionAsync(token);
            }
            var answer = await Task.Run(() => _session.SendAsync(text, paths, token), token);
            if (ApiMode)
            {
                ApiVerified = true;
            }
            else
            {
                RefreshLimits();
            }
            Transcript.Message("SealBot", answer, MessageKind.Answer, text);
        });
    }

    private void Cancel()
    {
        Transcript.Detail("Cancellation requested", null, "Stop selected.");
        _state.Cancel();
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _running = completion;
        var operation = _state.Begin();
        Transcript.Begin();
        try
        {
            await action(operation);
            Transcript.Detail("Execution completed", null, "Operation finished.");
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            Transcript.Detail("Execution cancelled", null, "Cancellation observed by the active operation.");
            Transcript.Message("SealBot", "Run stopped.");
        }
        catch (Exception ex) when (ex.GetBaseException() is AccountChangedException)
        {
            if (Reset())
            {
                _subscription.InvalidateAccount();
            }
            Transcript.Message("SealBot", ex.GetBaseException().Message, MessageKind.Error);
        }
        catch (Exception ex)
        {
            var reason = ex.GetBaseException().Message;
            Transcript.Detail("Execution failed", null, $"{ex.GetType().Name}: {reason}");
            Transcript.Message("SealBot", reason, MessageKind.Error, connecting: _state.Connecting);
        }
        finally
        {
            if (_state.Connecting)
            {
                LoadServers();
            }
            _running = null;
            _state.Complete();
            completion.TrySetResult();
            if (!_closing)
            {
                FocusRequested?.Invoke(false);
            }
        }
    }

    private void SelectMode(ResearchMode mode, bool selected)
    {
        if (selected && Idle && _session.Mode != mode)
        {
            _session.Mode = mode;
            Notify(nameof(SingleMode));
            Notify(nameof(AutoMode));
            Notify(nameof(WorkflowMode));
            Notify(nameof(TeamMode));
        }
    }

    private void Refresh()
    {
        Notify(null);
        foreach (var command in new[] { Send, Stop, NewChat, ManageMemory, ManageLibrary,
            ManageTasks, Attach, RemoveFile,
                     UseExample, Connect, ToggleConnections, SwitchTheme, OpenProviders, OpenModels,
                     OpenEfforts, ReloadLimits, SelectProvider, ManageAccount })
        {
            command.Refresh();
        }
    }

    private void UpdateLayout()
    {
        Notify(nameof(Welcome));
        Notify(nameof(ShowActivity));
        Notify(nameof(ShowExamples));
        Notify(nameof(ShowDraftHint));
        UseExample.Refresh();
    }

    private void Notify(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public event PropertyChangedEventHandler? PropertyChanged;
    internal event Action<bool>? FocusRequested;
    internal event Action? DraftReset;
    internal event Action? ProvidersRequested;
    internal event Action? ModelsRequested;
    internal event Action? EffortsRequested;
    internal event Action? CloseMenuRequested;
    internal event Func<bool>? ConfirmSwitch;
    internal event Func<bool>? ConfirmLogout;
    public ChatCommand OpenProviders { get; }
    public ChatCommand OpenModels { get; }
    public ChatCommand OpenEfforts { get; }
    public ChatCommand SelectProvider { get; }
    public ChatCommand ManageAccount { get; }
    public ChatCommand ReloadLimits { get; }
    internal bool ApiVerified { get; private set; }
    public bool ApiMode => _subscription.ApiMode;
    internal string? Account => _subscription.Account;
    internal string? Plan => _subscription.Plan;
    internal string ConnectionHint => _subscription.ConnectionHint;
    internal string LimitsHint => _subscription.LimitsHint;
    internal bool Loading => _subscription.Loading;
    internal IReadOnlyList<ChatLimit> Limits => _subscription.Limits;
    internal IReadOnlyList<ChatModel> Models => _subscription.Models;
    internal ChatModel? Model => _subscription.Model;
    internal string? Effort => _subscription.Effort;

    internal event Action<MemoryViewModel>? MemoryRequested;
    internal event Action<LibraryViewModel>? LibraryRequested;
    internal void SetTaskActivity(bool active)
    {
        BackgroundTask = active;
        Notify(nameof(BackgroundTask));
    }

    public bool BackgroundTask { get; private set; }
    internal event Action? TasksRequested;
    public ChatCommand ManageTasks { get; }
    public ChatCommand ManageLibrary { get; }
    public bool LibraryActive => _session.Library is not null;
    public string LibraryLabel => _session.Library?.Entry.Name ?? "Library";
    public string LibraryHint => _session.Library is { } library
        ? $"{library.Entry.Name} · {library.Knowledge.Documents.Length} documents · " +
            (library.Entry.Skill is null ? "No skill" : Path.GetFileName(Path.GetDirectoryName(library.Entry.Skill)))
        : "Manage skills and knowledge bases";
    public ChatCommand ManageMemory { get; }
    public bool MemoryEnabled => _memoryProfile is not null;
    public string MemoryHint => MemoryEnabled ? $"Memory · {_memoryProfile}" : "Manage memory";
    public TranscriptViewModel Transcript { get; } = new();
    public ChatCommand Send { get; }
    public ChatCommand Stop { get; }
    public ChatCommand NewChat { get; }
    public ChatCommand Attach { get; }
    public ChatCommand RemoveFile { get; }
    public ChatCommand UseExample { get; }
    public ChatCommand Connect { get; }
    public ChatCommand ToggleConnections { get; }
    public ChatCommand SwitchTheme { get; }
    public bool SingleMode
    {
        get => _session.Mode == ResearchMode.Single;
        set => SelectMode(ResearchMode.Single, value);
    }
    public bool AutoMode
    {
        get => _session.Mode == ResearchMode.Auto;
        set => SelectMode(ResearchMode.Auto, value);
    }
    public bool WorkflowMode
    {
        get => _session.Mode == ResearchMode.Workflow;
        set => SelectMode(ResearchMode.Workflow, value);
    }
    public bool TeamMode
    {
        get => _session.Mode == ResearchMode.Team;
        set => SelectMode(ResearchMode.Team, value);
    }
    public bool Dark => _desktop.IsDark;
    public string ThemeAction => Dark ? "Switch to light theme" : "Switch to dark theme";
    public bool Busy => _state.Busy;
    public bool Idle => !Busy && !_closing && !_subscription.Restoring;
    public bool ReadOnly => _closing || (Busy && !_state.Waiting);
    public bool ShowSend => !Busy || _state.Waiting;
    public bool Thinking => Busy && !_state.Connecting && !_state.Waiting && !_state.Stopping;
    public string Status => _state.Status;
    public string Placeholder => _state.Placeholder;
    public string SendAction => _state.Waiting ? "Reply" : "Send";
    public string SendHint => SendAction + " (Enter)";
    public bool Empty => Draft.Length == 0;
    public bool Welcome => !Busy && !Transcript.HasContent;
    public bool ShowActivity => !Welcome;
    public bool ShowExamples => Welcome && Empty && Files.Count == 0;
    public bool ShowDraftHint => Welcome && !ShowExamples;
    public IReadOnlyList<AttachmentChip> Files { get; private set; } = [];
    public IReadOnlyList<ServerInfo> Servers { get; private set; } = [];
    public string ServerCount => $"MCP · {Servers.Count}";
    public bool NoServers => Servers.Count == 0;
    public bool ConnectionsOpen
    {
        get => _connectionsOpen;
        private set
        {
            _connectionsOpen = value;
            Notify(nameof(ConnectionsOpen));
        }
    }

    public string Draft
    {
        get => _draft;
        set
        {
            if (_draft == value)
            {
                return;
            }
            _draft = value;
            Notify(nameof(Draft));
            Notify(nameof(Empty));
            Send.Refresh();
            UpdateLayout();
        }
    }

    private readonly ConversationState _state = new();
    private string? _memoryProfile;
    private readonly SubscriptionState _subscription;
    private readonly IChatSession _session;
    private readonly IDesktopActions _desktop;
    private readonly SynchronizationContext _context;
    private TaskCompletionSource? _running;
    private Task? _shutdown;
    private string _draft = string.Empty;
    private bool _connectionsOpen;
    private bool _closing;
}
