using System.ComponentModel;
using System.IO;
using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Controls saved research tasks independently of the current desktop chat.</summary>
internal sealed class TasksViewModel : INotifyPropertyChanged
{
    internal TasksViewModel(IWorkStore store, ILibraryCatalog libraries, IWorkResultExporter exporter,
        Func<Func<IWorkEngine, Task<WorkItem>>, CancellationToken, Task<WorkItem>> schedule)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(libraries);
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(exporter);
        _exporter = exporter;
        _store = store;
        Libraries = libraries;
        Board = new DashboardModel(store, this);
        _schedule = schedule;
        New = new ChatCommand(_ => RequestSelection(null), () => Idle);
        Refresh = new ChatCommand(_ => Board.RefreshAsync(), () => Idle);
        Attach = new ChatCommand(_ => Pick(), () => Idle && Creating);
        ChooseLibrary = new ChatCommand(_ =>
        {
            PickLibrary?.Invoke(_library?.Entry.Name, library =>
            {
                _library = library;
                Update();
                return true;
            });
        }, () => Idle && Creating);
        Clear = new ChatCommand(_ => ClearFiles(), () => Idle && Creating && _files.Length > 0);
        Start = new ChatCommand(_ => RunAsync(), () => Idle && Creating
            && !string.IsNullOrWhiteSpace(_goal) && MemoryOptions.IsProfileName(_name.Trim()));
        InspectSource = new ChatCommand(value =>
        {
            if (value is string id && EvidenceView.Contains(id))
            {
                _focus = id;
                Section = EVIDENCE;
            }
        }, () => Inspecting);
        ClearFocus = new ChatCommand(_ =>
        {
            _focus = null;
            Update();
        }, () => Focused);
        Approve = new ChatCommand(_ => Try(() => Decide(true)), () => ApprovalPending);
        Deny = new ChatCommand(_ => Try(() => Decide(false)), () => ApprovalPending);
        Answer = new ChatCommand(_ => TryAndRefreshAsync(SaveReply),
            () => Idle && Waiting && !string.IsNullOrWhiteSpace(_reply));
        Resume = new ChatCommand(_ => RunAsync(), () => CanContinue);
        Replan = new ChatCommand(_ => RunAsync(true), () => CanContinue);
        Pause = new ChatCommand(_ => Try(() => ApplyChange(_store.Pause(_item!.Name))),
            () => _item?.State is WorkState.Running or WorkState.Planning);
        Cancel = new ChatCommand(_ => Try(CancelTask), () => _item is { } item
            && item.State is not (WorkState.Completed or WorkState.Cancelled));
        Edit = new ChatCommand(_ => TryAndRefreshAsync(EditPending), () => Idle
            && _item?.State is WorkState.Paused or WorkState.Failed or WorkState.NeedsReview);
        Export = new ChatCommand(_ => Try(ExportAnswer), () => Idle && _item?.State == WorkState.Completed);
    }

    private void Decide(bool approve)
    {
        if (_item?.Approval is { } action && (!approve || Confirm?.Invoke(
            $"Allow one call to {action.Tool} with the displayed arguments?") == true))
        {
            ApplyChange(_store.Decide(_item.Name, action.Id, approve));
        }
    }

    private void ApplyChange(WorkItem updated)
    {
        Board.CancelRefresh();
        Items = [.. Items.Select(item => item.Name == updated.Name ? updated : item)];
        Select(updated);
        Board.ApplyChange(updated);
    }

    private void SaveReply()
    {
        Select(_store.Answer(_item!, _reply));
        Message = "Answer saved. Resume when ready.";
    }

    private void Pick()
    {
        if (PickFiles?.Invoke() is { Length: > 0 } paths)
        {
            _files = paths;
            Update();
        }
    }

    private void ClearFiles()
    {
        _files = [];
        Update();
    }

    private void CancelTask()
    {
        if (_item is { } item && Confirm?.Invoke("Cancel this task permanently? Completed steps stay on disk.") == true)
        {
            ApplyChange(_store.Cancel(item));
            _stop?.Cancel();
        }
    }

    private void EditPending()
    {
        if (_item is not { } item)
        {
            return;
        }
        if (!Editing)
        {
            Section = PLAN;
            Pending = string.Join(Environment.NewLine, item.Steps.Skip(item.Results.Length));
            Editing = true;
            return;
        }
        var steps = Pending.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries
            | StringSplitOptions.TrimEntries);
        Select(_store.Edit(item, steps));
    }

    private void ExportAnswer()
    {
        if (PickOutput?.Invoke() is { } path)
        {
            _exporter.Export(_item!, path);
            Message = $"Saved {Path.GetFileName(path)}";
        }
    }

    private void RequestSelection(WorkItem? item)
    {
        if (Editing && _item is { } current
            && Pending != string.Join(Environment.NewLine, current.Steps.Skip(current.Results.Length))
            && Confirm?.Invoke("Discard unsaved changes to the task plan?") != true)
        {
            // WPF can ignore a selection notification during its own source update.
            if (SynchronizationContext.Current is { } ui)
            {
                ui.Post(_ => NotifySelection(), null);
            }
            else
            {
                NotifySelection();
            }
            return;
        }
        Select(item);
    }

    private void NotifySelection() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected)));

    private void Select(WorkItem? item)
    {
        if (_item?.Name != item?.Name)
        {
            _section = OVERVIEW;
            _focus = null;
        }
        if (_item?.Name != item?.Name || _item?.Question != item?.Question)
        {
            _reply = string.Empty;
        }
        _item = item;
        _name = item?.Name ?? string.Empty;
        _library = null;
        Profile = string.Empty;
        _goal = item?.Goal ?? string.Empty;
        _files = item?.Files.Select(file => file.Path).ToArray() ?? [];
        Web = item?.Web ?? false;
        _adaptive = item?.Route is not null;
        Parallel = item?.Parallel ?? false;
        Mcp = item?.ConnectorId is not null;
        PlanOnly = true;
        Validate = item?.Validate ?? false;
        Editing = false;
        Message = item?.Interrupted == true ? "Interrupted. Resume to retry the unfinished step."
            : item?.Failure is { } failure ? $"Step {failure.Step} · {failure.Phase} · {failure.Code}"
            : item?.Error ?? string.Empty;
        Update();
    }

    private async Task TryAndRefreshAsync(Action action)
    {
        bool changed = false;
        Try(() =>
        {
            action();
            changed = !Editing;
        });
        if (changed)
        {
            string message = Message;
            await Board.RefreshAsync();
            if (message.Length > 0 && Message.Length == 0)
            {
                Message = message;
                Update();
            }
        }
    }

    internal void Apply(WorkListing listing, string? name)
    {
        ArgumentNullException.ThrowIfNull(listing);
        if (!Idle || Editing)
        {
            return;
        }
        Items = listing.Items;
        if ((name ?? _item?.Name) is { } selected)
        {
            Select(Items.FirstOrDefault(item => item.Name == selected));
        }
        if (!listing.Unreadable.IsEmpty)
        {
            Message = "Unreadable saved tasks: " + string.Join(", ", listing.Unreadable);
        }
        Update();
    }

    internal void ReportLoadError(string message)
    {
        Message = message;
        Update();
    }

    internal WorkSetup CreateSetup()
    {
        if (Adaptive)
        {
            return new WorkSetup { Files = _files, PlanOnly = PlanOnly, Adaptive = true };
        }
        return new WorkSetup
        {
            Parallel = Parallel,
            Files = _files,
            Mcp = Mcp,
            Web = Web,
            PlanOnly = PlanOnly,
            Validate = Validate,
            Profile = string.IsNullOrWhiteSpace(Profile) ? null : Profile.Trim(),
            Knowledge = _library?.Entry.Documents.ToArray() ?? [],
            Preview = _library?.Preview,
            Skill = _library?.Entry.Skill is { } path ? Path.GetDirectoryName(path) : null
        };
    }

    private async Task RunAsync(bool replan = false)
    {
        Board.CancelRefresh();
        var selected = _item;
        if (replan && Confirm?.Invoke("Use a model request to replace the pending plan for review?") != true)
        {
            return;
        }
        string name = _name.Trim();
        string goal = _goal.Trim();
        var setup = CreateSetup();
        var ui = SynchronizationContext.Current;
        using var stop = new CancellationTokenSource();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _stop = stop;
        _running = finished.Task;
        Message = "Starting…";
        Update();
        void Show(WorkItem item)
        {
            if (ui is null)
            {
                Select(item);
            }
            else
            {
                ui.Send(_ => Select(item), null);
            }
        }
        string? failure = null;
        try
        {
            var result = await _schedule(engine => selected is null
                ? engine.CreateAsync(name, goal, setup, Show, stop.Token)
                : engine.ResumeReviewedAsync(selected, replan, Show, stop.Token), stop.Token);
            Select(result);
        }
        catch (Exception ex)
        {
            failure = ex is OperationCanceledException ? "Execution stopped." : ex.Message;
        }
        finally
        {
            _stop = null;
            _running = null;
            await Board.RefreshAsync();
            if (failure is not null)
            {
                Message = failure;
            }
            Update();
            finished.TrySetResult();
        }
    }

    internal Task StopAsync()
    {
        _stop?.Cancel();
        return Task.WhenAll(_running ?? Task.CompletedTask, Board.StopAsync());
    }

    private void Try(Action action)
    {
        Message = string.Empty;
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException
            or ArgumentException or InvalidDataException or KeyNotFoundException or System.Text.Json.JsonException)
        {
            Message = ex.Message;
        }
        Update();
    }

    private void Update()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        foreach (var command in new[] { New, Refresh, Attach, ChooseLibrary, Clear,
            Start, Resume, Replan, Pause, Cancel,
                     Edit, Export, Answer, Approve, Deny, InspectSource, ClearFocus })
        {
            command.Refresh();
        }
    }

    internal Func<string[]>? PickFiles { get; set; }
    internal Func<string?>? PickOutput { get; set; }
    internal Func<string, bool>? Confirm { get; set; }
    public event PropertyChangedEventHandler? PropertyChanged;
    public DashboardModel Board { get; }
    public ChatCommand New { get; }
    public ChatCommand Refresh { get; }
    internal Action<string?, Func<ChatLibrary?, bool>>? PickLibrary { get; set; }
    public ChatCommand ChooseLibrary { get; }
    public string LibraryName => _library?.Entry.Name ?? "No library";
    public string Profile { get; set; } = string.Empty;
    public ChatCommand Attach { get; }
    public ChatCommand Clear { get; }
    public ChatCommand Start { get; }
    public ChatCommand Replan { get; }
    public ChatCommand Approve { get; }
    public ChatCommand Deny { get; }
    public bool Adaptive
    {
        get => _adaptive;
        set
        {
            if (_adaptive != value)
            {
                _adaptive = value;
                Update();
            }
        }
    }

    public bool ManualOptions => !Adaptive;
    public bool Parallel { get; set; }
    public string Graph => _item is { Parallel: true } item ? $"Dependencies   {item.Graph}" : string.Empty;
    public bool Mcp { get; set; }
    public bool ApprovalPending => _item is { Active: true, Approval.Granted: null };
    public string ApprovalText => _item?.Approval is { } action
        ? System.Text.Json.JsonSerializer.Serialize(action.Tool) + "\n" + action.Arguments : string.Empty;
    public ChatCommand Answer { get; }
    public bool Waiting => _item?.State == WorkState.WaitingForInput;
    public string Question => _item?.Question ?? string.Empty;
    public string Reply
    {
        get => _reply;
        set
        {
            _reply = value;
            Answer.Refresh();
        }
    }
    public ChatCommand Resume { get; }
    public ChatCommand Pause { get; }
    public ChatCommand Cancel { get; }
    public ChatCommand Edit { get; }
    public ChatCommand Export { get; }
    private bool CanContinue => Idle && !Editing
        && _item?.State is WorkState.Paused or WorkState.Failed or WorkState.NeedsReview;
    public bool Idle => _running is null;
    public bool Creating => _item is null;
    public bool Inspecting => !Creating;
    public bool Editing { get; private set; }
    public string EditLabel => Editing ? "Save steps" : "Edit plan";
    public string ResumeLabel => _item?.State == WorkState.Failed ? "Retry" : "Resume";
    public bool Web { get; set; }
    public bool Validate { get; set; }
    public bool PlanOnly { get; set; } = true;
    public string Pending { get; set; } = string.Empty;
    public string Message { get; private set; } = string.Empty;
    public string FileNames => _files.Length == 0
        ? "No files selected" : string.Join(", ", _files.Select(Path.GetFileName));
    public string Sources => (Web ? "Web enabled · " : "Web off · ") + FileNames;
    public string Status => _item is null ? "New task" : $"{StatusName} · {_item.Results.Length}/{_item.Steps.Length}";
    private string StatusName => _item?.State switch
    {
        WorkState.WaitingForInput => "Waiting for input",
        WorkState.NeedsReview => "Needs review",
        _ => _item?.State.ToString() ?? string.Empty
    };
    public string Latest => _item?.Results.LastOrDefault() ?? "No steps completed yet.";
    public string CurrentLabel => _item?.State is WorkState.Running ? "Current step" : "Task progress";
    public double Progress => _item is { Steps.Length: > 0 } item ? (double)item.Results.Length / item.Steps.Length : 0;
    public string Usage => _item is null ? string.Empty
        : $"{TaskEvidenceView.Count(_item.Requests, "request")} · " +
            $"{TaskEvidenceView.Count(_item.Tools, "tool")} · {_item.Tokens:N0} tokens · " +
            $"{_item.Elapsed.TotalSeconds:N1}s · {TaskEvidenceView.Cost(_item.EstimatedUsd)}";
    public ChatCommand InspectSource { get; }
    public ChatCommand ClearFocus { get; }
    public IReadOnlyList<string> Sections { get; } = [OVERVIEW, PLAN, EVIDENCE, FINDINGS, TIMELINE, REPORT];
    public string Section
    {
        get => _section;
        set
        {
            if (value != _section && Sections.Contains(value))
            {
                _section = value;
                if (value != EVIDENCE)
                {
                    _focus = null;
                }
                Update();
            }
        }
    }

    public bool ShowMetrics
    {
        get => Section == TIMELINE;
        set => Section = value ? TIMELINE : PLAN;
    }
    public bool ShowResults => Section == PLAN;
    public bool ShowOverview => Section == OVERVIEW;
    public bool ShowEvidence => Section == EVIDENCE;
    public bool ShowFindings => Section == FINDINGS;
    public bool ShowNotes => ShowFindings && Notes.Length > 0;
    public bool ShowReport => Section == REPORT;
    public bool Focused => _focus is not null;
    public bool ShowClaims => ShowFindings || ShowReport;
    public string NextStep => _item is not { } item ? string.Empty : item.State switch
    {
        WorkState.Completed => "Report ready",
        WorkState.WaitingForInput => "Your input is needed",
        WorkState.NeedsReview => "Review the pending draft in Plan",
        WorkState.Cancelled => "Task cancelled",
        _ => item.Steps.Skip(item.Results.Length).FirstOrDefault() ?? "Preparing the plan"
    };
    private TaskEvidenceView EvidenceView => new(_item, _focus, ShowReport);
    public string Summary => EvidenceView.Summary;
    public string Checks => EvidenceView.Checks;
    public string RouteDescription => EvidenceView.RouteDescription;
    public string Report => EvidenceView.Report;
    public string Notes => EvidenceView.Notes;
    public IEnumerable<WorkSource> Observations => EvidenceView.Observations;
    public string EvidenceHint => EvidenceView.EvidenceHint;
    public string ClaimsLabel => EvidenceView.ClaimsLabel;
    public IEnumerable<object> Claims => EvidenceView.Claims;
    public string Budget => EvidenceView.Budget;
    public string Coverage => EvidenceView.Coverage;
    public IEnumerable<object> Measurements => EvidenceView.Measurements;
    public string Details => _item is null ? string.Empty
        : (Parallel ? Graph + "\n\n" : string.Empty) + Review + string.Join("\n\n",
        _item.Steps.Select((step, index) => index < _item.Results.Length
            ? $"✓  {index + 1}. {step}\n{_item.Results[index]}"
            : $"{(_item.Active && index == _item.Results.Length ? "●" : "○")}  {index + 1}. {step}"));
    private string Review => _item?.PendingDraft is { } draft
        ? $"Draft · {draft.Reason}\n{draft.Answer}\n{string.Join("\n", draft.Evidence.Conflicts)}\n\n"
        : string.Empty;
    public IReadOnlyList<WorkItem> Items { get; private set; } = [];

    public WorkItem? Selected
    {
        get => _item;
        set
        {
            if (Idle && value is not null && value != _item)
            {
                RequestSelection(value);
            }
        }
    }

    public string Name
    {
        get => _name;
        set
        {
            _name = value;
            Start.Refresh();
        }
    }

    public string Goal
    {
        get => _goal;
        set
        {
            _goal = value;
            Start.Refresh();
        }
    }

    internal ILibraryCatalog Libraries { get; }

    private readonly IWorkResultExporter _exporter;
    private readonly IWorkStore _store;
    private readonly Func<Func<IWorkEngine, Task<WorkItem>>, CancellationToken, Task<WorkItem>> _schedule;
    private bool _adaptive;
    private string _name = string.Empty;
    private ChatLibrary? _library;
    private string _reply = string.Empty;
    private string _goal = string.Empty;
    private string[] _files = [];
    private const string OVERVIEW = "Overview";
    private const string PLAN = "Plan";
    private const string FINDINGS = "Findings";
    private const string EVIDENCE = "Evidence";
    private const string TIMELINE = "Timeline";
    private const string REPORT = "Report";
    private string _section = OVERVIEW;
    private string? _focus;
    private WorkItem? _item;
    private Task? _running;
    private CancellationTokenSource? _stop;
}
