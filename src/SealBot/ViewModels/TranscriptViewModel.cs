using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using SimpleAgent.Models.Documents;

namespace SealBot;

/// <summary>Keeps messages and timed execution steps in order across display changes.</summary>
internal sealed class TranscriptViewModel : INotifyPropertyChanged
{
    internal TranscriptViewModel() => Entries = new ReadOnlyObservableCollection<object>(_entries);

    internal void Begin()
    {
        _current = null;
        _clock.Restart();
    }

    internal void Clear()
    {
        _current = null;
        _entries.Clear();
        SetContent(false);
    }

    internal void Message(string author, string message, MessageKind kind = MessageKind.Notice,
        string question = "", bool connecting = false, int? position = null,
        ImmutableArray<KnowledgePassage> references = default, LibraryReport? retrieval = null)
    {
        _current = null;
        _entries.Add(new ChatMessage(author, message, kind, question, connecting)
        {
            Position = position,
            Retrieval = retrieval,
            References = references.IsDefault ? [] : references
        });
        SetContent(true);
    }

    internal void Detail(string label, string? summary, string description)
    {
        if (_current is null)
        {
            _current = new RunLogViewModel();
            _current.Display(ActivityMode, TraceMode);
            _entries.Add(_current);
        }
        _current.Append(_clock.Elapsed, label, summary, description);
        SetContent(HasContent || _current.Visible);
    }

    private void Select(string mode)
    {
        if (_mode == mode)
        {
            return;
        }
        _mode = mode;
        bool hasContent = false;
        foreach (var item in Entries)
        {
            if (item is RunLogViewModel group)
            {
                group.Display(ActivityMode, TraceMode);
            }
            hasContent |= item is ChatMessage or RunLogViewModel { Visible: true };
        }
        HasContent = hasContent;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    private void SetContent(bool visible)
    {
        if (HasContent != visible)
        {
            HasContent = visible;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasContent)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ReadOnlyObservableCollection<object> Entries { get; }
    public bool HasContent { get; private set; }
    public bool AnswerMode
    {
        get => _mode == nameof(AnswerMode);
        set { if (value) Select(nameof(AnswerMode)); }
    }
    public bool ActivityMode
    {
        get => _mode == nameof(ActivityMode);
        set { if (value) Select(nameof(ActivityMode)); }
    }
    public bool TraceMode
    {
        get => _mode == nameof(TraceMode);
        set { if (value) Select(nameof(TraceMode)); }
    }

    private readonly ObservableCollection<object> _entries = [];
    private readonly Stopwatch _clock = new();
    private RunLogViewModel? _current;
    private string _mode = nameof(ActivityMode);
}
