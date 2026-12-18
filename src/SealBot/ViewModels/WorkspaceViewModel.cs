using System.Collections.Immutable;
using System.ComponentModel;
using System.IO;
using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Edits one account's projects and opens the linked conversations through local history.</summary>
internal sealed class WorkspaceViewModel : INotifyPropertyChanged
{
    internal WorkspaceViewModel(IWorkspaceStore store, IChatArchive archive, ProviderIdentity owner, ChatHeader? source)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(owner);
        _store = store;
        _archive = archive;
        _owner = owner;
        _source = source;
        Create = Action(() => SaveAsync(ResearchProject.Create(Name)));
        Rename = Action(() => SaveAsync(Current with { Name = Name.Trim() }));
        AddChat = Action(AddAsync);
        RemoveChat = Action(() => SaveAsync(Current with { Chats = Current.Chats.Remove(SelectedChat) }));
        Delete = Action(DeleteAsync);
        Inspect = Action(InspectAsync);
        Explore = Action(ExploreAsync);
        ContinueChat = new ChatCommand(Navigate, () => !Busy);
        Export = Action(ExportAsync);
        AddEntry = Action(() => WriteEntryAsync(false));
        UpdateEntry = Action(() => WriteEntryAsync(true));
        Resolve = Action(ResolveAsync);
        DeleteEntry = Action(DeleteEntryAsync);
        SaveMemory = Action(() => SaveAsync(Current with
        {
            Details = Current.Details with { Memory = Memory.Trim() }
        }));
        UseMemory = Action(QueueAsync);
    }

    private ChatCommand Action(Func<Task> action) => new(_ => RunAsync(action), () => !Busy);

    private async Task RunAsync(Func<Task> action)
    {
        Busy = true;
        Notice = string.Empty;
        Notify();
        try
        {
            await action();
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            Notice = error is ArgumentException or InvalidOperationException
                ? error.Message : "Could not complete the operation. Check names and storage, then reopen.";
        }
        finally
        {
            Busy = false;
            Notify();
        }
    }

    internal async Task LoadAsync(ProjectId? selected = null)
    {
        var items = await Task.Run(() => _store.Projects(_owner));
        Projects = items;
        Project = items.FirstOrDefault(item => item.Id == selected) ?? items.FirstOrDefault();
        Notify();
    }

    private async Task SaveAsync(ResearchProject project)
    {
        await Task.Run(() => _store.SaveProject(_owner, project));
        await LoadAsync(project.Id);
    }

    private async Task AddAsync()
    {
        var chat = _source ?? throw new InvalidOperationException("Select a conversation in Local history first.");
        if (Current.Chats.Any(item => item.Id == chat.Id))
        {
            throw new InvalidOperationException("This chat is already in the project.");
        }
        await SaveAsync(Current with { Chats = Current.Chats.Add(chat) });
    }

    private async Task DeleteAsync()
    {
        var project = Current;
        if (Confirm?.Invoke($"Delete “{project.Name}” and its notes? The original chats will remain.") == true)
        {
            await Task.Run(() => _store.DeleteProject(_owner, project));
            await LoadAsync();
        }
    }

    private Task StoreEntriesAsync(ImmutableArray<NotebookEntry> entries) =>
        SaveAsync(Current with { Details = Current.Details with { Entries = entries } });

    private Task WriteEntryAsync(bool edit)
    {
        var entries = Current.Details.Entries;
        var edited = edit ? SelectedEntry : null;
        var next = new NotebookEntry(edited?.Id ?? Guid.NewGuid(), Kind, Draft.Trim(),
            Kind == NotebookKind.Question && edited?.Resolved == true);
        next.Validate();
        return StoreEntriesAsync(edited is null ? entries.Add(next) : entries.Replace(edited, next));
    }

    private Task ResolveAsync()
    {
        var item = SelectedEntry;
        if (item.Kind != NotebookKind.Question)
        {
            throw new InvalidOperationException("Select a question to resolve or reopen.");
        }
        return StoreEntriesAsync(Current.Details.Entries.Replace(item, item with { Resolved = !item.Resolved }));
    }

    private Task DeleteEntryAsync() => Confirm?.Invoke("Remove this notebook entry?") == true
        ? StoreEntriesAsync(Current.Details.Entries.Remove(SelectedEntry)) : Task.CompletedTask;

    private Task QueueAsync()
    {
        if (Memory != Current.Details.Memory || string.IsNullOrWhiteSpace(Memory))
        {
            throw new InvalidOperationException("Save a nonempty memory before using it.");
        }
        Queued = Current;
        Notice = "Close the workspace and send a question in the linked chat to review sharing.";
        return Task.CompletedTask;
    }

    private async Task ExportAsync()
    {
        var project = Current;
        if (Confirm?.Invoke($"Export all linked questions, answers, notes and evidence for “{project.Name}” " +
            "to an unencrypted file?") != true || ExportPath?.Invoke() is not { } path)
        {
            return;
        }
        await Task.Run(() => _store.ExportProject(_owner, project, path));
        Notice = "Research report exported.";
    }

    private void Navigate(object? target)
    {
        if (target is not ChatHeader chat || !Chats.Contains(chat))
        {
            Notice = "Select a linked conversation or source.";
            Notify();
            return;
        }
        RequestedChat = chat;
        CloseRequested?.Invoke();
    }

    private void FilterSources()
    {
        string filter = Filter.Trim();
        Sources = [.. _sources.Where(item => item.Label.Contains(filter, StringComparison.OrdinalIgnoreCase))];
        SelectedSource = Sources.FirstOrDefault();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Sources)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedSource)));
    }

    private async Task ExploreAsync()
    {
        var project = Current;
        var result = await Task.Run(() =>
        {
            var snapshot = _store.Capture(_owner, project);
            return (snapshot.Links, snapshot.Unavailable, snapshot.Sources);
        });
        _sources = result.Sources;
        FilterSources();
        Links = result.Links;
        Link = Links.FirstOrDefault();
        Notice = $"{_sources.Length} sources · {Links.Length} evidence links · {result.Unavailable} unavailable";
    }

    private async Task InspectAsync()
    {
        var chat = SelectedChat;
        var saved = await Task.Run(() => _archive.Read(_owner, chat));
        Preview = saved.Markdown();
    }

    private void Notify() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

    private ResearchProject Current => Project ?? throw new InvalidOperationException("Select a project first.");
    private ChatHeader SelectedChat => Chat ?? throw new InvalidOperationException("Select a linked chat first.");

    public ResearchProject? Project
    {
        get => _project;
        set
        {
            if (ReferenceEquals(_project, value))
            {
                return;
            }
            _project = value;
            Name = value?.Name ?? string.Empty;
            Memory = value?.Details.Memory ?? string.Empty;
            Queued = null;
            Entries = [.. (value?.Details.Entries ?? [])
                .OrderByDescending(item => item.Kind == NotebookKind.Finding)];
            Entry = null;
            Draft = string.Empty;
            Kind = NotebookKind.Note;
            Chat = value?.Chats.FirstOrDefault();
            Preview = string.Empty;
            _sources = [];
            _filter = string.Empty;
            Sources = [];
            SelectedSource = null;
            Links = [];
            Link = null;
            Notify();
        }
    }

    internal event Action? CloseRequested;
    internal ChatHeader? RequestedChat { get; private set; }
    public ChatCommand ContinueChat { get; }
    public ImmutableArray<ProjectSource> Sources { get; private set; } = [];
    public ProjectSource? SelectedSource { get; set; }
    public string Filter
    {
        get => _filter;
        set
        {
            _filter = value;
            FilterSources();
        }
    }

    public string Overview => Project is null ? "Enter a name and choose Create to start your first project."
        : $"{Chats.Length} chats · {Entries.Count(item => item.Kind == NotebookKind.Finding)} findings · " +
            $"{Entries.Count(item => item.Kind == NotebookKind.Question && !item.Resolved)} open questions";

    public string Source => _source is null ? "Select a chat in Local history to link it." : $"Link · {_source.Title}";
    public string Name { get; set; } = string.Empty;
    public string Notice { get; private set; } = string.Empty;
    public string Preview { get; private set; } = string.Empty;
    public ImmutableArray<ResearchProject> Projects { get; private set; } = [];
    public ImmutableArray<ChatHeader> Chats => Project?.Chats ?? [];
    public ChatHeader? Chat { get; set; }
    public bool Busy { get; private set; }
    public bool Ready => !Busy;
    public ChatCommand Create { get; }
    public ChatCommand Rename { get; }
    public ChatCommand AddChat { get; }
    public ChatCommand RemoveChat { get; }
    public ChatCommand Delete { get; }
    internal ResearchProject? Queued { get; private set; }
    public string Memory { get; set; } = string.Empty;
    public ChatCommand SaveMemory { get; }
    public ChatCommand UseMemory { get; }
    private NotebookEntry SelectedEntry => Entry ?? throw new InvalidOperationException("Select a notebook entry.");

    public NotebookEntry? Entry
    {
        get => _entry;
        set
        {
            if (ReferenceEquals(value, _entry))
            {
                return;
            }
            _entry = value;
            Draft = value?.Text ?? string.Empty;
            Kind = value?.Kind ?? NotebookKind.Note;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Draft)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Kind)));
        }
    }

    public ImmutableArray<NotebookEntry> Entries { get; private set; } = [];
    public ImmutableArray<NotebookKind> Kinds { get; } = [.. Enum.GetValues<NotebookKind>()];
    public NotebookKind Kind { get; set; }
    public string Draft { get; set; } = string.Empty;
    public ChatCommand AddEntry { get; }
    public ChatCommand UpdateEntry { get; }
    public ChatCommand Resolve { get; }
    public ChatCommand DeleteEntry { get; }
    internal Func<string?>? ExportPath { get; set; }
    public ChatCommand Export { get; }
    public ChatCommand Explore { get; }
    public ImmutableArray<EvidenceLink> Links { get; private set; } = [];
    public EvidenceLink? Link
    {
        get => _link;
        set
        {
            if (!ReferenceEquals(value, _link))
            {
                _link = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Link)));
            }
        }
    }

    public ChatCommand Inspect { get; }
    public event PropertyChangedEventHandler? PropertyChanged;
    internal Func<string, bool>? Confirm { get; set; }

    private readonly IWorkspaceStore _store;
    private readonly IChatArchive _archive;
    private readonly ProviderIdentity _owner;
    private readonly ChatHeader? _source;
    private NotebookEntry? _entry;
    private ImmutableArray<ProjectSource> _sources = [];
    private string _filter = string.Empty;
    private EvidenceLink? _link;
    private ResearchProject? _project;
}
