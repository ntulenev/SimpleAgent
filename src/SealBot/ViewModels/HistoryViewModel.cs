using System.Collections.Immutable;
using System.ComponentModel;
using System.IO;
using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Coordinates local chat selection, retention, search and explicit cross-provider copies.</summary>
internal sealed class HistoryViewModel : INotifyPropertyChanged
{
    internal HistoryViewModel(IChatArchive? archive, Func<bool, ProviderIdentity?> owner,
        Func<SavedChat?, CancellationToken, Task> open, Action refresh, Func<bool> hasDraft)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(refresh);
        ArgumentNullException.ThrowIfNull(hasDraft);
        _hasDraft = hasDraft;
        _archive = archive;
        _owner = owner;
        _open = open;
        _refresh = refresh;
        Workspace = Command(ShowWorkspaceAsync);
        Search = Command(LoadAsync);
        SwitchList = Command(async () =>
        {
            _archived = !_archived;
            await LoadAsync();
        });
        ChangeSaving = Command(ChangeSavingAsync);
        StartTemporary = Command(() => CanReplace() ? StartAsync(null, true) : Task.CompletedTask);
        Open = Command(() => OpenAsync(Selected));
        Rename = Command(() => EditAsync(title: Title));
        Pin = Command(() => EditAsync(togglePin: true));
        Archive = Command(() => EditAsync(toggleArchive: true));
        Delete = Command(DeleteAsync);
        ForgetFiles = Command(ForgetFilesAsync);
        Copy = Command(CopyAsync);
        Export = Command(ExportAsync);
    }

    private ChatCommand Command(Func<Task> action) => new(_ => RunAsync(action), () => !Working && !_stopped);

    internal async Task InitializeAsync()
    {
        if (_archive is null)
        {
            return;
        }
        await RunAsync(async () =>
        {
            Saving = await Task.Run(() => _archive.Enabled);
            if (!Saving)
            {
                await StartAsync(null, false);
            }
        });
    }

    internal async Task StopAsync()
    {
        _stopped = true;
        var pending = _pending?.Task;
        _operation?.Cancel();
        if (pending is not null)
        {
            await pending;
        }
    }

    private CancellationToken Token => _operation?.Token ?? CancellationToken.None;

    internal bool LocalOnly => _archive is not null && !Saving;
    internal bool SaveFailed { get; private set; }

    internal Task ToggleAsync()
    {
        Visible = !Visible;
        Notify();
        return Visible ? RunAsync(LoadAsync) : Task.CompletedTask;
    }

    internal void Detach()
    {
        Active = null;
        _queued = null;
        _origin = null;
        Count = 0;
        FilesUnavailable = false;
        ExpectsLibrary = false;
        Items = [];
        Selected = null;
        Visible = false;
        Temporary = false;
        KeepEvidence = false;
        _archived = false;
        Query = Notice = string.Empty;
        Notify();
    }

    private async Task StartAsync(SavedChat? chat, bool temporary)
    {
        Token.ThrowIfCancellationRequested();
        await _open(chat, Token);
        Token.ThrowIfCancellationRequested();
        Active = chat?.Header;
        FilesUnavailable = chat?.FilesUnavailable == true;
        Count = chat?.Turns.Length ?? 0;
        ExpectsLibrary = chat?.DraftTurn?.Settings?.Library is not null;
        Temporary = temporary;
        Visible = false;
        Notify();
    }

    internal Task BranchAsync(int count, bool replace) => RunAsync(async () =>
    {
        if (!Saving || Temporary || (Active ?? _origin?.Source) is not { } source || count < 1 || count > Count)
        {
            throw new InvalidOperationException("Reopen a saved chat before branching.");
        }
        var owner = Current;
        var prefix = await Task.Run(() => _archive!.Read(owner, source, count));
        if (owner != Current)
        {
            throw new InvalidOperationException("The selected provider changed.");
        }
        if (replace)
        {
            prefix = prefix with
            {
                Selection = prefix.Selection.Prefix(prefix.Turns.Length - 1),
                DraftTurn = prefix.Turns[^1],
                Turns = prefix.Turns.RemoveAt(prefix.Turns.Length - 1)
            };
        }
        await StartAsync(prefix, false);
        Active = null;
        _origin = new ChatOrigin(source, prefix.Turns.Length);
        Notify();
    });

    internal async Task SaveContextAsync(ChatSelection selection, int count)
    {
        if (_archive is null || !Saving || Temporary || Active is not { } chat)
        {
            return;
        }
        if (count != Count || SaveFailed)
        {
            throw new InvalidOperationException("Reopen the saved conversation before changing its context.");
        }
        var owner = Current;
        var updated = await Task.Run(() => _archive.SelectContext(owner, chat, selection));
        Active = updated;
        Items = [.. Items.Select(item => item.Id == chat.Id ? updated : item)];
        if (Selected?.Id == chat.Id)
        {
            Selected = Active;
        }
        Notify();
    }

    internal async Task SaveAsync(ChatExchange turn, ProviderIdentity owner)
    {
        SaveFailed = false;
        if (_archive is null || !Saving || Temporary)
        {
            return;
        }
        try
        {
            Active = await Task.Run(() => _archive.Append(owner, Active, turn, _origin));
            _origin = null;
            Count++;
            if (Visible)
            {
                await LoadAsync();
            }
            Notify();
        }
        catch (Exception error) when (StorageError(error))
        {
            SaveFailed = true;
            Notice = "Answer displayed but history could not be updated. Check disk access or reopen the chat.";
            Notify();
        }
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_stopped || Working || _archive is null)
        {
            return;
        }
        using var operation = new CancellationTokenSource();
        _operation = operation;
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending = pending;
        Working = true;
        Notice = string.Empty;
        _refresh();
        Notify();
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            // The window is closing. Do not publish a stale history result.
        }
        catch (Exception error) when (StorageError(error))
        {
            Notice = "History unavailable or changed. Check access, refresh the list or choose a new export file.";
        }
        finally
        {
            Working = false;
            _operation = null;
            _pending = null;
            pending.TrySetResult();
            if (!_stopped)
            {
                _refresh();
                Notify();
            }
        }
    }

    private static bool StorageError(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidOperationException or ArgumentException or InvalidDataException;

    private ProviderIdentity Current => _owner(false)
        ?? throw new InvalidOperationException("The selected account is unavailable.");

    internal async Task<string?> TakeMemoryAsync(CancellationToken token)
    {
        var queued = _queued;
        _queued = null;
        if (queued is null || Temporary || !Saving || Active is not { } active
            || _archive is not IWorkspaceStore store)
        {
            return null;
        }
        var owner = Current;
        var projects = await Task.Run(() => store.Projects(owner), token);
        token.ThrowIfCancellationRequested();
        var project = projects.SingleOrDefault(item => item.Id == queued.Id && item.Revision == queued.Revision);
        if (project is null || !project.Chats.Any(chat => chat.Id == active.Id) || owner != Current)
        {
            throw new InvalidOperationException("The selected project changed. Review it before sharing memory.");
        }
        string memory = project.Details.Memory;
        return Approve($"Share this memory from “{project.Name}” with the chat provider? " +
            $"It may remain in provider context. Choose No to send without it.\n\n{memory}") ? memory : null;
    }

    internal async Task BindResearchAsync(TasksViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var owner = _owner(false);
        var store = _archive as IWorkspaceStore;
        model.BindProjects(null, null, []);
        if (!Temporary && Saving && store is not null && owner is not null)
        {
            var projects = await Task.Run(() => store.Projects(owner));
            if (owner == _owner(false))
            {
                model.BindProjects(store, owner, projects);
            }
        }
    }

    private async Task ShowWorkspaceAsync()
    {
        if (_archive is not IWorkspaceStore store)
        {
            return;
        }
        var model = new WorkspaceViewModel(store, _archive, Current, Selected ?? Active);
        await model.LoadAsync();
        Token.ThrowIfCancellationRequested();
        WorkspaceRequested?.Invoke(model);
        if (model.RequestedChat is { } requested)
        {
            await OpenAsync(requested);
            return;
        }
        _queued = model.Queued;
        if (_queued is { } queued)
        {
            if (Temporary || !Saving || !queued.Chats.Any(chat => chat.Id == Active?.Id))
            {
                _queued = null;
                Notice = "Open a saved conversation linked to this project before using its memory.";
                return;
            }
            Notice = $"Review memory from {queued.Name} on the next send.";
        }
    }

    private async Task LoadAsync()
    {
        Items = [];
        Selected = null;
        if (_owner(false) is not { } owner)
        {
            Notice = "Sign in to browse this account’s chats.";
            return;
        }
        string query = Query;
        var items = await Task.Run(() => _archive!.List(owner, _archived, query));
        Token.ThrowIfCancellationRequested();
        Items = items;
        Selected = Items.FirstOrDefault(item => item.Id == Active?.Id);
    }

    internal bool Approve(string message) => Confirm?.Invoke(message) == true;

    internal bool CanReplace() =>
        !_hasDraft() || Approve("Discard your unsent message and attachment selection?");

    private async Task ChangeSavingAsync()
    {
        if (!CanReplace() || Confirm?.Invoke(Saving
            ? "Stop saving new chats? This starts a blank chat. Existing history will remain on this device."
            : "Save completed questions, answers and citations on this device? This starts a blank chat.") != true)
        {
            return;
        }
        bool enabled = !Saving;
        await Task.Run(() => _archive!.Enabled = enabled);
        Saving = enabled;
        await StartAsync(null, false);
    }

    private async Task OpenAsync(ChatHeader? chat)
    {
        if (chat is null || !CanReplace())
        {
            return;
        }
        var owner = Current;
        var saved = await Task.Run(() => _archive!.Read(owner, chat));
        if (owner == Current)
        {
            await StartAsync(saved, !Saving);
        }
    }

    private async Task EditAsync(string? title = null, bool togglePin = false, bool toggleArchive = false)
    {
        if (Selected is not { } chat || title is not null && string.IsNullOrWhiteSpace(title))
        {
            return;
        }
        var displayed = Active ?? _origin?.Source;
        if (displayed?.Id == chat.Id && displayed.Revision != chat.Revision)
        {
            Notice = "This chat changed elsewhere. Reopen it before editing its details.";
            return;
        }
        var owner = Current;
        var updated = await Task.Run(() => _archive!.Edit(owner, chat, title ?? chat.Title,
            togglePin ? !chat.Pinned : chat.Pinned, toggleArchive ? !chat.Archived : chat.Archived));
        if (_origin?.Source.Id == updated.Id)
        {
            _origin = _origin with { Source = updated };
        }
        if (Active?.Id == updated.Id)
        {
            Active = updated;
        }
        await LoadAsync();
        Selected = Items.FirstOrDefault(item => item.Id == updated.Id);
    }

    private async Task ForgetFilesAsync()
    {
        if (Selected is not { } chat || (Active ?? _origin?.Source)?.Id == chat.Id && !CanReplace()
            || !Approve($"Remove saved attachments from “{chat.Title}”? " +
            "This closes the chat if open. Messages, original files and other chats will stay intact."))
        {
            return;
        }
        var owner = Current;
        await Task.Run(() => _archive!.ForgetFiles(owner, chat));
        if ((Active ?? _origin?.Source)?.Id == chat.Id)
        {
            await StartAsync(null, false);
        }
        await LoadAsync();
        Notice = "Saved attachments removed.";
    }

    private async Task DeleteAsync()
    {
        if (Selected is not { } chat || (Active ?? _origin?.Source)?.Id == chat.Id && !CanReplace()
            || Confirm?.Invoke($"Delete “{chat.Title}” and its local messages and files?") != true)
        {
            return;
        }
        var owner = Current;
        await Task.Run(() => _archive!.Delete(owner, chat));
        if ((Active ?? _origin?.Source)?.Id == chat.Id)
        {
            await StartAsync(null, false);
        }
        await LoadAsync();
    }

    private async Task ExportAsync()
    {
        if (Selected is not { } chat || ExportPath?.Invoke() is not { } path)
        {
            return;
        }
        var owner = Current;
        await Task.Run(() => _archive!.Export(owner, chat, path));
        Notice = "Markdown saved.";
    }

    private async Task CopyAsync()
    {
        if (!Saving || Selected is not { } chat)
        {
            return;
        }
        var owner = Current;
        if (_owner(true) is not { } destination)
        {
            Notice = "Sign in to ChatGPT before copying a conversation.";
            return;
        }
        string target = destination.Provider == ProviderIdentity.CODEX ? "ChatGPT" : "the configured API";
        if (Confirm?.Invoke($"Copy “{chat.Title}” to {target} history on this device? " +
            "Files and library settings stay behind. Continuing shares recent messages with that provider.") != true)
        {
            return;
        }
        await Task.Run(() => _archive!.Copy(owner, destination, chat));
        Notice = $"Copied locally. Switch to {target} and open History.";
    }

    private void Notify() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

    internal event Action<WorkspaceViewModel>? WorkspaceRequested;
    public ChatCommand Workspace { get; }

    public event PropertyChangedEventHandler? PropertyChanged;
    internal event Func<string, bool>? Confirm;
    internal event Func<string?>? ExportPath;
    internal bool FilesUnavailable { get; private set; }
    internal bool ExpectsLibrary { get; private set; }
    internal int Count { get; private set; }
    internal ChatHeader? Active { get; private set; }
    public bool Working { get; private set; }
    public bool Visible { get; private set; }
    public bool Saving { get; private set; }
    public bool KeepEvidence { get; set; }
    public bool Temporary { get; private set; }
    public string Notice { get; private set; } = string.Empty;
    public string Query { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public ImmutableArray<ChatHeader> Items { get; private set; } = [];
    public ChatHeader? Selected
    {
        get => _selected;
        set
        {
            if (_selected != value)
            {
                _selected = value;
                Title = value?.Title ?? string.Empty;
                Notify();
            }
        }
    }
    public bool HasSelection => Selected is not null;
    public bool Empty => !Working && Items.IsEmpty;
    public string PinLabel => Selected?.Pinned == true ? "Unpin" : "Pin";
    public string ArchiveLabel => _archived ? "Restore" : "Archive";
    public string ListLabel => _archived ? "Recent chats" : "Archived chats";
    public string Heading => _archived ? "Archived" : "Chat history";
    public string Retention => Saving ? "Turn saving off" : "Enable saving";
    public string Status => !Saving ? "History off" : Temporary ? "Temporary chat"
        : _origin is null ? "Local history" : "New branch";
    public ChatCommand ChangeSaving { get; }
    public ChatCommand Search { get; }
    public ChatCommand SwitchList { get; }
    public ChatCommand StartTemporary { get; }
    public ChatCommand Open { get; }
    public ChatCommand Pin { get; }
    public ChatCommand Archive { get; }
    public ChatCommand ForgetFiles { get; }
    public ChatCommand Delete { get; }
    public ChatCommand Rename { get; }
    public ChatCommand Export { get; }
    public ChatCommand Copy { get; }
    private CancellationTokenSource? _operation;
    private TaskCompletionSource? _pending;
    private bool _stopped;
    private ChatOrigin? _origin;
    private ChatHeader? _selected;
    private ResearchProject? _queued;
    private bool _archived;
    private readonly Func<bool, ProviderIdentity?> _owner;
    private readonly Func<SavedChat?, CancellationToken, Task> _open;
    private readonly IChatArchive? _archive;
    private readonly Action _refresh;
    private readonly Func<bool> _hasDraft;
}
