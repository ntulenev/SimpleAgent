using System.ComponentModel;
using System.IO;
using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Edits explicit local notes without handing management capabilities to a model.</summary>
internal sealed class MemoryViewModel : INotifyPropertyChanged
{
    internal MemoryViewModel(IMemoryWorkspace store, Func<bool> reset)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(reset);
        _store = store;
        _reset = reset;
        _profile = store.ActiveProfile ?? string.Empty;
        Activate = new ChatCommand(_ => Switch(_profile.Trim()), () =>
            !string.IsNullOrWhiteSpace(_profile) && _profile.Trim() != _store.ActiveProfile);
        Disable = new ChatCommand(_ => Switch(null), () => Enabled);
        Find = new ChatCommand(_ => FindAsync(), () => Enabled && _search is null
            && !string.IsNullOrWhiteSpace(_query));
        NewNote = new ChatCommand(_ => ClearEditor(), () => Enabled);
        Save = new ChatCommand(_ => Try(SaveNote), () => Enabled && !string.IsNullOrWhiteSpace(_editor)
            && _editor.Length <= MemoryOptions.MAX_TEXT_LENGTH && _editor != Selected?.Text);
        Delete = new ChatCommand(_ => Try(DeleteNote), () => Selected is not null);
        Reload();
    }

    private void Switch(string? profile)
    {
        if (profile is not null && !MemoryOptions.IsProfileName(profile))
        {
            Show("Use 1–64 letters A–Z, digits, hyphens or underscores.");
            return;
        }
        if (Confirm?.Invoke("Start a new chat? This clears the draft, attachments and any named session pointer. "
            + "Saved notes stay on disk.")
            != true)
        {
            return;
        }
        if (!_reset())
        {
            Show("Could not clear the previous chat. The profile stayed the same.");
            return;
        }
        CancelSearch();
        _store.SelectProfile(profile);
        _profile = profile ?? string.Empty;
        _query = string.Empty;
        _all = [];
        Items = [];
        ClearEditor();
        Show(string.Empty);
        Try(Reload);
    }

    internal void CancelSearch()
    {
        _search?.Cancel();
        _search = null;
    }

    private async Task FindAsync()
    {
        var query = _query.Trim();
        var profile = _store.ActiveProfile;
        using var search = new CancellationTokenSource();
        _search = search;
        Show("Searching…");
        try
        {
            var matches = await Task.Run(() => _store.FindAsync(query, search.Token), search.Token);
            if (!search.IsCancellationRequested && profile == _store.ActiveProfile)
            {
                Items = matches;
                if (_selected is not null && !Items.Contains(_selected))
                {
                    ClearEditor();
                }
                Show($"Related notes: {matches.Count}");
            }
        }
        catch (OperationCanceledException) when (search.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (!search.IsCancellationRequested)
            {
                Show("Cannot search local notes.");
            }
        }
        finally
        {
            if (_search == search)
            {
                _search = null;
                Refresh();
            }
        }
    }

    private void Reload()
    {
        CancelSearch();
        _all = Enabled ? _store.Notes() : [];
        Filter();
    }

    private void Filter()
    {
        Items = string.IsNullOrWhiteSpace(_query) ? _all : _all
            .Where(item => item.Text.Contains(_query.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        if (_selected is not null && !Items.Contains(_selected))
        {
            ClearEditor();
        }
        Refresh();
    }

    internal void Propose(MemorySuggestion candidate)
    {
        if (_store.ActiveProfile != candidate.Profile)
        {
            return;
        }
        ClearEditor();
        _proposal = candidate;
        Kind = candidate.Kind;
        Editor = candidate.Text;
        Show("Review before saving.");
    }

    private void SaveNote()
    {
        var review = new MemoryReview(_store, Kind, _editor, _selected, _proposal);
        bool keepBoth = false;
        if (review.Conflict is { } existing)
        {
            keepBoth = Confirm?.Invoke(
                $"Possible conflicts: {review.ConflictCount}. Latest note #{existing.Id}:\n{existing.Text}\n\n"
                + "Keep both? Choose No to cancel and edit the existing note instead.") == true;
            if (!keepBoth)
            {
                return;
            }
        }
        if (_proposal is { } proposal && Confirm?.Invoke(
            $"Save this note to {proposal.Profile}? Matching notes can be sent to the chat model.") != true)
        {
            return;
        }
        _store.Save(review, keepBoth);
        _query = string.Empty;
        ClearEditor();
        Reload();
        Show("Note saved.");
    }

    private void DeleteNote()
    {
        if (_selected is not { } note || Confirm?.Invoke("Delete this note from the active profile?") != true)
        {
            return;
        }
        bool removed = _store.Forget(note.Id);
        ClearEditor();
        Reload();
        Show(removed ? "Note deleted." : "This note no longer exists.");
    }

    private void Try(Action operation)
    {
        try
        {
            operation();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException)
        {
            Show(ex is InvalidOperationException or ArgumentException ? ex.Message : "Cannot access local notes.");
        }
    }

    private void ClearEditor()
    {
        _proposal = null;
        _selected = null;
        _editor = string.Empty;
        Kind = MemoryNote.Kinds[0];
        Show(string.Empty);
    }

    private void Show(string message)
    {
        Message = message;
        Refresh();
    }

    private void Refresh()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        Activate.Refresh();
        Disable.Refresh();
        Save.Refresh();
        Delete.Refresh();
        NewNote.Refresh();
        Find.Refresh();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    internal Func<string, bool>? Confirm { get; set; }
    public ChatCommand Activate { get; }
    public ChatCommand Disable { get; }
    public ChatCommand Save { get; }
    public ChatCommand Delete { get; }
    public ChatCommand Find { get; }
    public ChatCommand NewNote { get; }
    public string Message { get; private set; } = string.Empty;
    public bool Enabled => _store.ActiveProfile is not null;
    public bool IsNew => Selected is null;
    public IReadOnlyList<string> Kinds => MemoryNote.Kinds;
    public string Kind { get; set; } = MemoryNote.Kinds[0];
    public string Source => Selected?.Source ?? _proposal?.Source ?? "Manual";
    public int MaxLength => MemoryOptions.MAX_TEXT_LENGTH;
    public string Counter => $"{_editor.Length} / {MaxLength}";
    public string Status => Enabled ? $"Active · {_store.ActiveProfile}" : "Off";
    public string RecallHint => _store.SemanticEnabled
        ? "Local embeddings use your notes and questions. Storage is unencrypted. "
            + "Matching notes go to the chat model."
        : "Notes stay in an unencrypted local database. Up to four matching notes go to the chat model.";
    public string EmptyHint => !Enabled ? "Choose a profile to access its notes."
        : _all.Count == 0 ? "Add the first note below." : "No matching notes.";
    public bool Empty => Items.Count == 0;
    public string SaveLabel => IsNew ? "Add note" : "Save changes";
    public IReadOnlyList<MemoryNote> Items { get; private set; } = [];

    public MemoryNote? Selected
    {
        get => _selected;
        set
        {
            if (value == _selected)
            {
                return;
            }
            _proposal = null;
            _selected = value;
            _editor = value?.Text ?? string.Empty;
            Kind = value?.Kind ?? MemoryNote.Kinds[0];
            Show(string.Empty);
        }
    }

    public string Profile
    {
        get => _profile;
        set
        {
            _profile = value;
            Activate.Refresh();
        }
    }

    public string Query
    {
        get => _query;
        set
        {
            CancelSearch();
            Message = string.Empty;
            _query = value;
            Filter();
        }
    }

    public string Editor
    {
        get => _editor;
        set
        {
            _editor = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Counter)));
            Save.Refresh();
        }
    }

    private readonly IMemoryWorkspace _store;
    private readonly Func<bool> _reset;
    private IReadOnlyList<MemoryNote> _all = [];
    private CancellationTokenSource? _search;
    private MemorySuggestion? _proposal;
    private MemoryNote? _selected;
    private string _profile;
    private string _query = string.Empty;
    private string _editor = string.Empty;
}
