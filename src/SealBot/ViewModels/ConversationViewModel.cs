using System.Collections.Immutable;
using System.ComponentModel;
using System.IO;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;

namespace SealBot;

/// <summary>Coordinates one desktop conversation and its commands on the caller's synchronization context.</summary>
internal sealed class ConversationViewModel : INotifyPropertyChanged, IChatFeedback, IAsyncDisposable
{
    internal ConversationViewModel(Func<IChatFeedback, IChatSession> createSession, IDesktopActions desktop,
        SynchronizationContext context, ISubscriptionPreferences preferences, ISubscriptionAccess access,
        IChatArchive? archive = null)
    {
        ArgumentNullException.ThrowIfNull(createSession);
        ArgumentNullException.ThrowIfNull(desktop);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(preferences);
        ArgumentNullException.ThrowIfNull(access);
        _desktop = desktop;
        _context = context;
        _session = createSession(this);
        History = new HistoryViewModel(archive, HistoryOwner, OpenSavedChatAsync, Refresh, HasDraft);
        Branch = AnswerCommand(SavedAnswerAction.Branch);
        EditQuestion = AnswerCommand(SavedAnswerAction.Edit);
        Regenerate = AnswerCommand(SavedAnswerAction.Regenerate);
        ShowHistory = new ChatCommand(_ => History.ToggleAsync(), () => Idle);
        _subscription = new SubscriptionState(_session, preferences, access, () => _closing, Refresh,
            () => Transcript.Message("SealBot",
                "Could not save your preferences. Changes apply to this session only."));
        _operation = new ConversationOperation(_state, Transcript, _subscription, Reset, LoadServers, FinishOperation);
        Send = new ChatCommand(_ => SubmitAsync(), () => !_subscription.Restoring
            && !_subscription.ChoiceRequired && !ReadOnly && !string.IsNullOrWhiteSpace(Draft));
        Stop = new ChatCommand(_ => Cancel(), () => Busy && !_state.Stopping && !_closing);
        NewChat = new ChatCommand(_ =>
        {
            if (History.CanReplace())
            {
                Reset();
            }
        }, () => Idle);
        Inspect = new ChatCommand(_ => InspectAsync(), () => Idle && _conversation.Count > 0);
        ManageContext = new ChatCommand(_ => ContextRequested?.Invoke(), () => Idle && _conversation.Count > 0);
        Compact = new ChatCommand(_ => ChangeContextAsync(null), () => Idle && _conversation.Count > 0);
        TogglePin = new ChatCommand(value => value is ContextItem
            ? ChangeContextAsync(value) : Task.CompletedTask, () => Idle && _conversation.Count > 0);
        ManageTasks = new ChatCommand(_ => TasksRequested?.Invoke(), () => !_closing);
        ManageLibrary = new ChatCommand(_ => OpenLibrary(), () => Idle);
        ManageMemory = new ChatCommand(_ => OpenMemory(), () => Idle);
        ReviewMemory = new ChatCommand(_ => OpenMemory(_suggestion), () => Idle && HasSuggestion);
        DismissMemory = new ChatCommand(_ => DismissSuggestion(), () => Idle && HasSuggestion);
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
    public void ContextMeasured(ContextBudget budget) => _context.Send(_ => ShowBudget(budget), null);

    private void ShowBudget(ContextBudget? budget)
    {
        Meter = new ContextMeter(budget);
        Notify(nameof(Meter));
    }

    public ContextMeter Meter { get; private set; } = new(null);

    /// <inheritdoc/>
    public void Report(string label, string? summary, string trace)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(trace);
        _context.Send(_ => Transcript.Detail(label, summary, trace), null);
    }

    /// <inheritdoc/>
    public Task<string> AskAsync(string question, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(question);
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
            await _operation.StopAsync();
        }
        finally
        {
            _subscription.Cancel();
            await History.StopAsync();
            await _session.DisposeAsync();
        }
    }

    internal async Task RestoreProviderAsync()
    {
        await History.InitializeAsync();
        if (!_closing)
        {
            await _subscription.RestoreProviderAsync(Idle);
        }
    }

    private ProviderIdentity? HistoryOwner(bool other)
    {
        if (ApiMode != other)
        {
            return _session.ApiIdentity;
        }
        return Account is { } account ? ProviderIdentity.Codex(Model?.Id, ProviderIdentity.AccountKey(account)) : null;
    }

    private async Task OpenSavedChatAsync(SavedChat? chat, CancellationToken token)
    {
        var latest = chat?.DraftTurn ?? chat?.Turns.LastOrDefault();
        var settings = latest?.Settings;
        ChatLibrary? restored = null;
        if (settings?.Library is { } name && History.Approve(
            $"Reload “{name}” from the current documents and skill? Indexed folders include new files. "
            + "Local indexing stores text on disk and may send passages to a configured embedding service. "
            + "Choose No to open without it."))
        {
            var restorer = _desktop.LibraryRestorer;
            restored = await Task.Run(() => restorer.RestoreAsync(settings, _session, token), token);
        }
        var current = chat is not null && restored?.Index is { } index
            ? await Task.Run(() => index.CompareAsync(chat.Turns.SelectMany(turn =>
                turn.Evidence?.Report.Versions ?? []), token), token)
            : null;
        var conversation = chat is null ? new ConversationContext()
            : await Task.Run(() => ConversationContext.Restore(chat), token);
        token.ThrowIfCancellationRequested();
        ClearView();
        _conversation = conversation;
        _session.BeginLocalChat(_conversation.Reference);
        if (chat is null)
        {
            return;
        }
        if (chat.ContextUnavailable)
        {
            Transcript.Message("SealBot", "Context settings were damaged. Check your pins before continuing.",
                MessageKind.Error);
        }
        Draft = chat.DraftTurn?.Question ?? string.Empty;
        _session.LocalFiles = latest!.Files;
        _session.Library = restored;
        if (settings is not null)
        {
            _session.Mode = settings.Mode;
        }
        int position = 0;
        foreach (var turn in chat.Turns)
        {
            string names = turn.Settings is { Names.IsEmpty: false } input
                ? "\n\n📎 " + string.Join(" · ", input.Names) : string.Empty;
            Transcript.Message("You", turn.Question + names, MessageKind.User);
            Transcript.Message($"SealBot · {turn.Model}", turn.Answer, MessageKind.Answer, turn.Question,
                position: History.Saving ? ++position : null, references: turn.Evidence?.Passages ?? [],
                retrieval: turn.Evidence?.Report.ComparedWith(current));
            if (turn.EvidenceUnavailable)
            {
                Transcript.Message("Library", "Saved evidence failed verification and was skipped.");
            }
            if (!turn.Sources.IsEmpty)
            {
                Transcript.Message("Sources", string.Join(Environment.NewLine, turn.Sources));
            }
        }
        string files = latest.Files.IsEmpty ? "Reattach any files you need."
            : "Restored files: " + string.Join(" · ", latest.Files.Select(file => file.Name));
        string notice = chat.Turns.IsEmpty ? "Starting from the first question."
            : "Recent messages will be included with your next question.";
        Transcript.Message("SealBot", $"Local history · {notice} {files}");
        if (chat.FilesUnavailable)
        {
            Transcript.Message("SealBot", "Saved attachments are missing or damaged. No files were restored. " +
                "Reattach trusted copies before continuing.", MessageKind.Error);
        }
        if (settings?.Library is { } expected && restored is null)
        {
            Transcript.Message("SealBot", $"Library “{expected}” was not loaded. Review it in Library before use.");
        }
    }

    private bool HasDraft() => Draft.Length > 0 || Files.Count > 0;

    private ChatCommand AnswerCommand(SavedAnswerAction action) =>
        new(value => BranchAsync(value, action), () => Idle && History.Saving && !History.Temporary);

    private async Task BranchAsync(object? value, SavedAnswerAction action)
    {
        if (value is not ChatMessage { Position: int position } answer ||
            !Transcript.Entries.Any(entry => ReferenceEquals(entry, answer)))
        {
            return;
        }
        bool replace = action != SavedAnswerAction.Branch;
        bool regenerate = action == SavedAnswerAction.Regenerate;
        bool hasDraft = HasDraft();
        string prompt = regenerate
            ? "Send the saved question again with the current model in a new branch? " +
                "Only saved attachments can be reused. This starts a new request and may use tools." +
                (hasDraft ? " Your current draft will be discarded." : string.Empty)
            : "Discard the draft and start a branch?";
        if ((regenerate || hasDraft) && !History.Approve(prompt))
        {
            return;
        }
        await History.BranchAsync(position, replace);
        if (_closing)
        {
            return;
        }
        if (History.Notice.Length > 0)
        {
            Transcript.Message("SealBot", History.Notice, MessageKind.Error);
            return;
        }
        if (regenerate)
        {
            if (History.FilesUnavailable || History.ExpectsLibrary && !LibraryActive || !Send.CanExecute(null))
            {
                Transcript.Message("SealBot", "Nothing sent. Check the context and send the draft when ready.");
                return;
            }
            await Send.ExecuteAsync();
            return;
        }
        Transcript.Message("SealBot", replace
            ? "Edit the question and send it to save a new branch. The original stays intact."
            : "New branch · Send a message to save it separately. The original stays intact.");
        FocusRequested?.Invoke(replace);
    }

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
        if (ChooseProvider && ApiMode == api || ApiMode != api && ((!Transcript.HasContent && Files.Count == 0) ||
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
        if (Idle && ChooseProvider && api == ApiMode)
        {
            _subscription.Switch(api);
            Refresh();
            return true;
        }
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

        return _operation.RunAsync(token => _subscription.ChangeAccountAsync(() => Reset(), token));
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

    internal IDesktopInputLoader Inputs => _session.Inputs;
    internal ILibraryCatalog Libraries => _desktop.Libraries;

    internal LibraryViewModel CreateLibraryEditor(ILibraryCatalog catalog) =>
        new(catalog, _session.Skills, _session.Attachments, Inputs, _session.Library?.Entry.Name, ApplyLibrary)
        {
            Embeddings = _session.Embeddings,
            Window = _session.ContextWindow
        };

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

    private void DismissSuggestion()
    {
        _suggestion = null;
        Notify(nameof(HasSuggestion));
    }

    private async Task SuggestAsync(string text, int? position)
    {
        if (History.Temporary || _memoryProfile is not { } profile)
        {
            return;
        }
        var candidate = MemorySuggestion.Detect(profile, text, position.HasValue ? History.Active?.Id : null,
            position ?? _conversation.Count);
        if (candidate is null)
        {
            return;
        }
        try
        {
            var store = _session.Memory;
            var notes = await Task.Run(store.Notes);
            if (store.ActiveProfile == profile && !notes.Any(note =>
                note.Text.Trim().Equals(candidate.Text, StringComparison.OrdinalIgnoreCase)))
            {
                _suggestion = candidate;
                Notify(nameof(HasSuggestion));
            }
        }
        catch (Exception ex) when (IsMemoryError(ex))
        {
            ReportMemoryError();
        }
    }

    private void OpenMemory(MemorySuggestion? candidate = null)
    {
        try
        {
            ConnectionsOpen = false;
            var editor = new MemoryViewModel(_session.Memory, Reset);
            if (candidate is not null)
            {
                editor.Propose(candidate);
            }
            DismissSuggestion();
            MemoryRequested?.Invoke(editor);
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
        DismissSuggestion();
        Inspection = string.Empty;
        ContextNotice = DEFAULT_CONTEXT_NOTICE;
        _conversation = new ConversationContext();
        ShowBudget(null);
        History.Detach();
        if (History.LocalOnly)
        {
            _session.BeginLocalChat(null);
        }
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
        await _operation.RunAsync(async token =>
        {
            await Task.Run(() => _session.ConnectAsync(path, token), token);
            ConnectionsOpen = true;
        });
    }

    private ContextBudget? LatestBudget() =>
        Meter.Budget ?? (_session.ContextWindow is { } window
            ? new ContextBudget(0, ConversationContext.DEFAULT_RESERVE, window, 0, false)
            : null);

    private async Task InspectAsync()
    {
        string draft = Draft.Trim();
        var active = _session.Library?.Entry.Name ?? "none";
        var files = Files.Count > 0 ? Files.Count : _session.LocalFiles.Length;
        await _operation.RunAsync(async token =>
        {
            Inspection = string.Empty;
            var budget = LatestBudget();
            var preview = await Task.Run(
                () => _conversation.Inspect(draft, budget, _session.AutoCompactPercent), token);
            token.ThrowIfCancellationRequested();
            Inspection = $"Library · {active}   |   Selected or retained files · {files}\n\n" + preview;
        });
    }

    private async Task ChangeContextAsync(object? item)
    {
        if (!Idle || _conversation.Count == 0)
        {
            return;
        }
        if (item is ContextItem entry && !_conversation.Matches(entry))
        {
            return;
        }
        var selection = item is ContextItem pin
            ? _conversation.Selection.Toggle(pin.Position, _conversation.Count)
            : _conversation.Selection with { Through = _conversation.Count };
        await _operation.RunAsync(async token =>
        {
            try
            {
                var budget = LatestBudget();
                var replay = await Task.Run(() => _conversation.Compact(
                    budget?.Window ?? ConversationContext.DEFAULT_WINDOW,
                    budget?.Reserve ?? ConversationContext.DEFAULT_RESERVE, selection.Pins), token);
                token.ThrowIfCancellationRequested();
                await History.SaveContextAsync(selection, _conversation.Count);
                _session.ReplaceContext(replay);
                _conversation.Install(replay, selection);
                Inspection = replay;
                ContextNotice = $"Context rebuilt locally · {_conversation.Count} exchanges · " +
                    $"{selection.Pins.Count} pinned. Your transcript is unchanged.";
                Transcript.Message("SealBot", ContextNotice);
            }
            catch (Exception error) when (error is InvalidOperationException or IOException)
            {
                ContextNotice = error.Message;
                Transcript.Message("SealBot", ContextNotice, MessageKind.Error);
            }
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

        if (text.Equals(COMPACT_COMMAND, StringComparison.OrdinalIgnoreCase))
        {
            Draft = string.Empty;
            if (_conversation.Count == 0)
            {
                Transcript.Message("SealBot", "Send a question before compacting this chat.");
                return;
            }
            await ChangeContextAsync(null);
            return;
        }

        DismissSuggestion();
        string[] paths = [.. _state.Paths];
        _session.RetainFiles = paths.Length != 0 && History.Saving && !History.Temporary && History.Approve(
            "Keep copies of these attachments in unencrypted local history for follow-ups? " +
            "Choose No to use them for this session only. Up to 32 MiB per selection.");
        var mode = _session.Mode;
        var names = string.Join(" · ", paths.Select(Path.GetFileName));
        Transcript.Message("You", names.Length == 0 ? text : text + "\n\n📎 " + names, MessageKind.User);
        Draft = string.Empty;
        _state.ClearFiles();
        UpdateFiles();
        await _operation.RunAsync(async token =>
        {
            if (ApiMode)
            {
                ApiVerified = false;
            }
            else
            {
                await _subscription.PrepareSubscriptionAsync(token);
            }
            Inspection = string.Empty;
            var memory = await History.TakeMemoryAsync(token);
            var budget = LatestBudget();
            var answer = await Task.Run(async () =>
            {
                var replay = _conversation.Prepare(text, budget, _session.AutoCompactPercent);
                token.ThrowIfCancellationRequested();
                if (replay is not null)
                {
                    _session.ReplaceContext(replay);
                    _conversation.Install(replay);
                    Report("Context", "Compacted earlier messages locally",
                        $"Started a fresh continuation through exchange {_conversation.Count}. No model call.");
                }
                _session.ProjectMemory = memory;
                try
                {
                    var response = await _session.SendAsync(text, paths, token);
                    _conversation.Complete(text, response);
                    return response;
                }
                finally
                {
                    _session.ProjectMemory = null;
                }
            }, token);
            if (ApiMode)
            {
                ApiVerified = true;
            }
            else
            {
                RefreshLimits();
            }
            int? savedPosition = null;
            if (History.Saving && !History.Temporary && HistoryOwner(false) is { } owner)
            {
                var retained = _session.LocalFiles;
                if (_session.RetainFiles && retained.IsEmpty)
                {
                    Transcript.Message("SealBot", "Selection exceeds 32 MiB. Files were not retained.");
                }
                var turn = new ChatExchange(text, answer, _session.Sources, owner.Model)
                {
                    Evidence = History.KeepEvidence && _session.Retrieval is { } report
                        ? new ChatEvidence(_session.LibraryPassages, report) : null,
                    Selection = _conversation.Selection,
                    Files = retained,
                    Settings = ChatSettings.Capture(mode, _session.Library, retained)
                };
                await History.SaveAsync(turn, owner);
                if (!History.SaveFailed)
                {
                    savedPosition = History.Count;
                }
            }
            Transcript.Message("SealBot", answer, MessageKind.Answer, text, position: savedPosition,
                references: _session.LibraryPassages, retrieval: _session.Retrieval);
            await SuggestAsync(text, savedPosition);
            if (History.SaveFailed && History.Saving && !History.Temporary)
            {
                Transcript.Message("SealBot", History.Notice, MessageKind.Error);
            }
        });
    }

    private void Cancel()
    {
        Transcript.Detail("Cancellation requested", null, "Stop selected.");
        _state.Cancel();
    }

    private void FinishOperation()
    {
        if (!_closing)
        {
            FocusRequested?.Invoke(false);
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
        foreach (var command in new[] { Send, Stop, NewChat, Branch, EditQuestion, Regenerate, ShowHistory,
            ManageMemory, ReviewMemory, DismissMemory,
            ManageLibrary, ManageTasks, Attach, RemoveFile, ManageContext, Inspect,
            Compact, TogglePin,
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
    internal bool ChooseProvider => _subscription.ChooseProvider;
    internal bool ChooseNewModel => _subscription.ChooseNewModel;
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
    internal event Action? ContextRequested;
    public string Inspection { get; private set; } = string.Empty;
    public ChatCommand Inspect { get; }
    public ChatCommand ManageContext { get; }
    public ChatCommand Compact { get; }
    public ChatCommand TogglePin { get; }
    public ImmutableArray<ContextItem> ContextItems => _conversation.Items();
    public string ContextNotice { get; private set; } = DEFAULT_CONTEXT_NOTICE;

    internal event Action? TasksRequested;
    public ChatCommand ManageTasks { get; }
    public ChatCommand ManageLibrary { get; }
    public bool LibraryActive => _session.Library is not null;
    public string LibraryLabel => _session.Library?.Entry.Name ?? "Library";
    public string LibraryHint => _session.Library is { } library
        ? $"{library.Entry.Name} · {library.Summary?.Files ?? library.Knowledge.Documents.Length} documents · " +
            (library.Entry.Skill is null ? "No skill" : Path.GetFileName(Path.GetDirectoryName(library.Entry.Skill)))
        : "Manage skills and knowledge bases";
    public bool HasSuggestion => _suggestion is not null;
    public ChatCommand ReviewMemory { get; }
    public ChatCommand DismissMemory { get; }
    public ChatCommand ManageMemory { get; }
    public bool MemoryEnabled => _memoryProfile is not null;
    public string MemoryHint => MemoryEnabled ? $"Memory · {_memoryProfile}" : "Manage memory";
    public TranscriptViewModel Transcript { get; } = new();
    public ChatCommand Send { get; }
    public ChatCommand Stop { get; }
    public HistoryViewModel History { get; }
    public ChatCommand Branch { get; }
    public ChatCommand EditQuestion { get; }
    public ChatCommand Regenerate { get; }
    public ChatCommand ShowHistory { get; }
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
    public bool Idle => !Busy && !History.Working && !_closing && !_subscription.Restoring;
    public bool ReadOnly => _closing || History.Working || (Busy && !_state.Waiting);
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

    private const string COMPACT_COMMAND = "/compact";
    private const string DEFAULT_CONTEXT_NOTICE =
        "Select an exchange to pin or unpin it. Compaction starts a fresh continuation without calling the model.";
    private readonly ConversationState _state = new();
    private MemorySuggestion? _suggestion;
    private string? _memoryProfile;
    private readonly SubscriptionState _subscription;
    private readonly IChatSession _session;
    private readonly IDesktopActions _desktop;
    private readonly SynchronizationContext _context;
    private readonly ConversationOperation _operation;
    private Task? _shutdown;
    private string _draft = string.Empty;
    private ConversationContext _conversation = new();
    private bool _connectionsOpen;
    private bool _closing;
}
