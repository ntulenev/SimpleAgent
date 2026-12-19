using System.Collections.Immutable;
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
        Approve = new ChatCommand(_ => WriteAsync(() => DecideAsync(true)), () => ApprovalPending);
        Deny = new ChatCommand(_ => WriteAsync(() => DecideAsync(false)), () => ApprovalPending);
        Answer = new ChatCommand(_ => WriteAsync(SaveReplyAsync),
            () => Idle && Waiting && !string.IsNullOrWhiteSpace(_reply));
        Resume = new ChatCommand(_ => RunAsync(), () => CanContinue);
        Replan = new ChatCommand(_ => RunAsync(true), () => CanContinue);
        Pause = new ChatCommand(_ => WriteAsync(PauseAsync),
            () => CanWrite && _item?.State is WorkState.Running or WorkState.Planning);
        Cancel = new ChatCommand(_ => WriteAsync(CancelTaskAsync), () => CanWrite && _item is { } item
            && item.State is not (WorkState.Completed or WorkState.Cancelled));
        Edit = new ChatCommand(_ => WriteAsync(EditPendingAsync), () => Idle
            && _item?.State is WorkState.Paused or WorkState.Failed or WorkState.NeedsReview);
        Export = new ChatCommand(_ => WriteAsync(ExportAnswerAsync),
            () => Idle && _item?.State == WorkState.Completed);
    }

    private async Task PauseAsync()
    {
        string name = _item!.Name;
        ApplyChange(await Task.Run(() => _store.Pause(name)));
    }

    private async Task DecideAsync(bool approve)
    {
        if (_item is { Approval: { } action } item && (!approve || Confirm?.Invoke(
            $"Allow one call to {action.Tool} with the displayed arguments?") == true))
        {
            ApplyChange(await Task.Run(() => _store.Decide(item.Name, action.Id, approve)));
        }
    }

    private void ApplyChange(WorkItem updated)
    {
        Board.CancelRefresh();
        Items = [.. Items.Select(item => item.Name == updated.Name ? updated : item)];
        Select(updated);
        Board.ApplyChange(updated);
    }

    private async Task SaveReplyAsync()
    {
        var item = _item!;
        string reply = _reply;
        ApplyChange(await Task.Run(() => _store.Answer(item, reply)));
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

    private async Task CancelTaskAsync()
    {
        if (_item is { } item && Confirm?.Invoke("Cancel this task permanently? Completed steps stay on disk.") == true)
        {
            ApplyChange(await Task.Run(() => _store.Cancel(item)));
            _stop?.Cancel();
        }
    }

    private async Task EditPendingAsync()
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
        ApplyChange(await Task.Run(() => _store.Edit(item, steps)));
    }

    private async Task ExportAnswerAsync()
    {
        if (PickOutput?.Invoke() is { } path)
        {
            var item = _item!;
            await Task.Run(() => _exporter.Export(item, path));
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
        _deep = item?.Research is not null;
        _team = item?.Research?.Team == true;
        if (item is null)
        {
            Scope = DEFAULT_SCOPE;
            Completion = DEFAULT_COMPLETION;
            Deliverable = DEFAULT_REPORT;
            Ceiling = string.Empty;
            Allowance = DEFAULT_ALLOWANCE;
            AllowCorrection = true;
        }
        Project = null;
        IncludeMemory = false;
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

    internal bool CanWrite => _writing is null;

    internal async Task WriteAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!CanWrite)
        {
            return;
        }
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _writing = pending.Task;
        Message = string.Empty;
        Update();
        Board.Notify();
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException
            or ArgumentException or InvalidDataException or KeyNotFoundException or System.Text.Json.JsonException)
        {
            Message = ex.Message;
        }
        finally
        {
            _writing = null;
            pending.TrySetResult();
            Update();
            Board.Notify();
        }
    }

    internal void Apply(WorkListing listing, string? name)
    {
        ArgumentNullException.ThrowIfNull(listing);
        if (_running is not null || Editing)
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

    internal void BindProjects(IWorkspaceStore? store, ProviderIdentity? owner,
        ImmutableArray<ResearchProject> projects)
    {
        Project = null;
        IncludeMemory = false;
        Projects = projects;
        _workspace = store;
        _owner = owner;
        Update();
    }

    private async Task<WorkSetup> PrepareAsync(WorkSetup setup, string goal, CancellationToken token)
    {
        if (setup.Research is not { } brief)
        {
            return setup;
        }
        if (Project is { } project && _workspace is { } store && _owner is { } owner)
        {
            var snapshot = await Task.Run(() => store.Capture(owner, project), token);
            setup = setup with
            {
                ProjectOwner = owner,
                Research = brief with
                {
                    Project = project.Name,
                    Context = ResearchInputs.Context(snapshot, IncludeMemory)
                }
            };
        }
        return await ResearchInputs.PrepareAsync(setup, goal, _library?.Index, Confirm, token);
    }

    internal WorkSetup CreateSetup()
    {
        if (Adaptive && !Deep)
        {
            return new WorkSetup { Files = _files, PlanOnly = PlanOnly, Adaptive = true };
        }
        return new WorkSetup
        {
            Research = Deep ? ResearchInputs.Read(Scope, Completion, Deliverable, Allowance, Ceiling) with
            {
                Team = Team,
                MaxCorrections = AllowCorrection ? ONE_CORRECTION : 0
            } : null,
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
            var setup = selected is null ? await PrepareAsync(CreateSetup(), goal, stop.Token) : null;
            var result = await _schedule(engine =>
            {
                if (selected is not null)
                {
                    return engine.ResumeReviewedAsync(selected, replan, Show, stop.Token);
                }
                if (setup!.Research?.Team == true && engine.ConfiguredRoutes.Count > 0)
                {
                    ConfirmRoutes(engine.ConfiguredRoutes, ui);
                }
                return engine.CreateAsync(name, goal, setup, Show, stop.Token);
            }, stop.Token);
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

    internal void ConfirmRoutes(IReadOnlyList<AgentRoute> routes, SynchronizationContext? ui)
    {
        ArgumentNullException.ThrowIfNull(routes);
        string list = string.Join("\n", routes.Select(route => $"{route.Role} · {route.Provider} · {route.Model}"));
        string message = "Allow these models to receive research inputs, including the brief and evidence?\n\n" + list;
        bool approved = false;
        if (ui is null)
        {
            approved = Confirm?.Invoke(message) == true;
        }
        else
        {
            ui.Send(_ => approved = Confirm?.Invoke(message) == true, null);
        }
        if (!approved)
        {
            throw new OperationCanceledException();
        }
    }

    internal Task StopAsync()
    {
        _stop?.Cancel();
        return Task.WhenAll(_running ?? Task.CompletedTask, _writing ?? Task.CompletedTask, Board.StopAsync());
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
    public bool Deep
    {
        get => _deep;
        set
        {
            if (_deep != value)
            {
                _deep = value;
                _team = false;
                if (value)
                {
                    Parallel = true;
                    PlanOnly = true;
                    Validate = true;
                }
                _adaptive = false;
                _library = null;
                Project = null;
                IncludeMemory = false;
                Update();
            }
        }
    }

    public bool Team
    {
        get => _team;
        set
        {
            if (_team != value)
            {
                _team = value;
                Update();
            }
        }
    }

    public bool AllowCorrection { get; set; } = true;
    public string Allowance { get; set; } = DEFAULT_ALLOWANCE;
    public string Ceiling { get; set; } = string.Empty;
    public string Scope { get; set; } = DEFAULT_SCOPE;
    public string Completion { get; set; } = DEFAULT_COMPLETION;
    public string Deliverable { get; set; } = DEFAULT_REPORT;
    public ImmutableArray<ResearchProject> Projects { get; private set; } = [];
    public ResearchProject? Project { get; set; }
    public bool IncludeMemory { get; set; }
    public bool Standard => !Deep;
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
    public bool ApprovalPending => CanWrite && _item is { Active: true, Approval.Granted: null };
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
    public bool Idle => _running is null && CanWrite;
    public bool Creating => _item is null;
    public bool Inspecting => !Creating;
    public bool Editing { get; private set; }
    public string EditLabel => Editing ? "Save steps" : "Edit plan";
    public string ResearchDetails => ResearchOverview.Describe(_item);
    public string StartLabel => Deep ? "Prepare plan" : "Start task";
    public string ResumeLabel => _item?.State == WorkState.Failed ? "Retry"
        : Deep && _item is { Results.IsEmpty: true, Steps.IsEmpty: false } ? "Approve and run" : "Resume";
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
    public IReadOnlyList<string> Sections => _item?.Research?.Team == true ? _teamSections
        : Deep ? _researchSections : _sections;
    public bool ShowTeam => _item?.Research?.Team == true && Section == TEAM;
    public IEnumerable<AgentRow> Agents => ShowTeam ? AgentRow.ForTask(_item!) : [];
    public string TeamSummary => ShowTeam ? AgentRow.Summary(_item!) : string.Empty;
    public bool ShowQuality => Deep && Section == QUALITY;
    public string QualitySummary => ShowQuality ? QualityRow.Summary(_item) : string.Empty;
    public IEnumerable<QualityRow> QualityRows => ShowQuality ? QualityRow.ForTask(_item) : [];
    public string QualityBudget => _item is not { } item ? string.Empty
        : $"Remaining · {item.Remaining.Requests} requests · {item.Remaining.Tools} tool calls · " +
            $"{item.Remaining.Tokens:N0} tokens";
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
        WorkState.NeedsReview when _item.PendingDraft?.Critique is not null => "Inspect the critique in Quality",
        WorkState.NeedsReview when _item.Review is { Ready: false } => "Review evidence gaps before resuming",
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

    private const int ONE_CORRECTION = 1;
    private const string DEFAULT_ALLOWANCE = "2";
    private const string DEFAULT_SCOPE = "Use approved sources only";
    private const string DEFAULT_COMPLETION = "Support each conclusion with evidence or state the gap";
    private const string DEFAULT_REPORT = "Research report with citations";
    private readonly IWorkResultExporter _exporter;
    private readonly IWorkStore _store;
    private readonly Func<Func<IWorkEngine, Task<WorkItem>>, CancellationToken, Task<WorkItem>> _schedule;
    private bool _adaptive;
    private string _name = string.Empty;
    private IWorkspaceStore? _workspace;
    private ProviderIdentity? _owner;
    private bool _deep;
    private ChatLibrary? _library;
    private bool _team;
    private string _reply = string.Empty;
    private string _goal = string.Empty;
    private string[] _files = [];
    private const string OVERVIEW = "Overview";
    private const string PLAN = "Plan";
    private const string FINDINGS = "Findings";
    private const string EVIDENCE = "Evidence";
    private const string TIMELINE = "Timeline";
    private const string REPORT = "Report";
    private const string TEAM = "Team";
    private const string QUALITY = "Quality";
    private static readonly IReadOnlyList<string> _sections = [OVERVIEW, PLAN, EVIDENCE, FINDINGS, TIMELINE, REPORT];
    private static readonly IReadOnlyList<string> _teamSections =
        [OVERVIEW, PLAN, TEAM, QUALITY, EVIDENCE, FINDINGS, TIMELINE, REPORT];
    private static readonly IReadOnlyList<string> _researchSections =
        [OVERVIEW, PLAN, QUALITY, EVIDENCE, FINDINGS, TIMELINE, REPORT];
    private string _section = OVERVIEW;
    private string? _focus;
    private WorkItem? _item;
    private Task? _running;
    private Task? _writing;
    private CancellationTokenSource? _stop;
}
