using System.ComponentModel;
using System.IO;
using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Controls saved research tasks independently of the current desktop chat.</summary>
internal sealed class TasksViewModel : INotifyPropertyChanged
{
    internal TasksViewModel(IWorkStore store, ILibraryCatalog libraries,
        Func<Func<IWorkEngine, Task<WorkItem>>, CancellationToken, Task<WorkItem>> schedule)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(libraries);
        ArgumentNullException.ThrowIfNull(schedule);
        _store = store;
        Libraries = libraries;
        Board = new DashboardModel(store, this);
        _schedule = schedule;
        New = new ChatCommand(_ => Select(null), () => Idle);
        Refresh = new ChatCommand(_ => Reload(), () => Idle);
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
            if (value is string id && AllSources.Any(entry => entry.Id == id))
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
        Answer = new ChatCommand(_ => Try(SaveReply), () => Idle && Waiting && !string.IsNullOrWhiteSpace(_reply));
        Resume = new ChatCommand(_ => RunAsync(), () => CanContinue);
        Replan = new ChatCommand(_ => RunAsync(true), () => CanContinue);
        Pause = new ChatCommand(_ => Try(() => Select(_store.Pause(_item!.Name))),
            () => _item?.State is WorkState.Running or WorkState.Planning);
        Cancel = new ChatCommand(_ => Try(CancelTask), () => _item is { } item
            && item.State is not (WorkState.Completed or WorkState.Cancelled));
        Edit = new ChatCommand(_ => Try(EditPending), () => Idle
            && _item?.State is WorkState.Paused or WorkState.Failed or WorkState.NeedsReview);
        Export = new ChatCommand(_ => Try(ExportAnswer), () => Idle && _item?.State == WorkState.Completed);
        Reload();
    }

    private void Decide(bool approve)
    {
        if (_item?.Approval is { } action && (!approve || Confirm?.Invoke(
            $"Allow one call to {action.Tool} with the displayed arguments?") == true))
        {
            Select(_store.Decide(_item.Name, action.Id, approve));
        }
    }

    private void SaveReply()
    {
        Select(_store.Answer(_item!, _reply));
        Reload();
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
            Select(_store.Cancel(item.Name));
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
        Select(_store.Edit(item.Name, steps));
        Reload();
    }

    private void ExportAnswer()
    {
        if (PickOutput?.Invoke() is { } path)
        {
            _item!.Export(path);
            Message = $"Saved {Path.GetFileName(path)}";
        }
    }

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
        Message = item?.Error == "Interrupted" ? "Interrupted. Resume to retry the unfinished step."
            : item?.Failure is { } failure ? $"Step {failure.Step} · {failure.Phase} · {failure.Code}"
            : item?.Error ?? string.Empty;
        Update();
    }

    private void Reload()
    {
        Try(() =>
        {
            var listing = _store.Inspect();
            Items = listing.Items;
            if (_item is not null)
            {
                Select(Items.FirstOrDefault(item => item.Name == _item.Name));
            }
            if (!listing.Unreadable.IsEmpty)
            {
                Message = "Unreadable saved tasks: " + string.Join(", ", listing.Unreadable);
            }
        });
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
        var selected = _item;
        if (replan && Confirm?.Invoke("Use a model request to replace the pending plan for review?") != true)
        {
            return;
        }
        string name = _name.Trim();
        string goal = _goal.Trim();
        var setup = CreateSetup();
        bool useSetup = setup.Adaptive || _library is not null || setup.Profile is not null
            || setup.Mcp || setup.Parallel;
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
                ? useSetup
                    ? engine.CreateAsync(name, goal, setup, Show, stop.Token)
                    : setup.Validate
                        ? engine.StartValidatedAsync(name, goal, setup.Files, setup.Web,
                            setup.PlanOnly, Show, stop.Token)
                        : engine.StartAsync(name, goal, setup.Files, setup.Web, setup.PlanOnly, Show, stop.Token)
                : replan ? engine.ReplanAsync(name, Show, stop.Token)
                : engine.ContinueAsync(name, selected.State == WorkState.Failed, Show, stop.Token), stop.Token);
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
            Reload();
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
        return _running ?? Task.CompletedTask;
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
        : $"{Count(_item.Requests, "request")} · {Count(_item.Tools, "tool")} · {_item.Tokens:N0} tokens · " +
            $"{_item.Elapsed.TotalSeconds:N1}s · {Cost(_item.EstimatedUsd)}";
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
    public string Summary => _item is not { } item ? string.Empty
        : $"{AllSources.Count()} sources · {AllClaims.Count(c => c.SourceId is not null)} linked claims · " +
            $"{item.Repairs} repairs · {item.Replans} replans";
    public string Checks => _item?.Validate == true ? "Quoted evidence required" : "Standard checks";
    public string RouteDescription => _item?.Route is { } route
        ? $"Adaptive · {route.Label}{Environment.NewLine}{route.Reason}" : string.Empty;
    public string Report => _item is { State: WorkState.Completed, Results.Length: > 0 } item
        ? item.Results[^1] : "The final report will appear after the task completes.";
    public string Notes => _item is not { } item ? string.Empty : string.Join("\n\n",
        item.Evidence.SelectMany(e => NotesFor(e, $"Step {e.Step}"))
            .Concat(item.PendingDraft is { } draft ? NotesFor(draft.Evidence, "Draft") : [])
            .Concat(item.Replies.Select(reply => $"Your decision · {reply.Question}\n{reply.Answer}")));

    private static IEnumerable<string> NotesFor(WorkEvidence evidence, string label) =>
        evidence.Conflicts.Select(note => $"{label} · Conflict\n{note}")
            .Concat(evidence.Assumptions.Select(note => $"{label} · Assumption\n{note}"))
            .Concat(evidence.Questions.Select(note => $"{label} · Open question\n{note}"));

    private IEnumerable<WorkSource> AllSources => (_item?.Evidence ?? []).SelectMany(e => e.Sources)
        .Concat(_item?.PendingDraft?.Evidence.Sources ?? []);
    private IEnumerable<WorkClaim> AllClaims => (_item?.Evidence ?? []).SelectMany(e => e.Claims);
    public IEnumerable<WorkSource> Observations => AllSources.Where(entry => !Focused || entry.Id == _focus);
    public string EvidenceHint => !AllSources.Any() ? "No recorded observations for this task."
        : Focused ? "Selected source" : "Saved excerpts · Select a claim in Findings to inspect its source.";
    private IEnumerable<WorkClaim> VisibleClaims => ShowReport
        ? (_item?.Evidence.FirstOrDefault(e => _item.State == WorkState.Completed
            && e.Step == _item.Results.Length)?.Claims ?? [])
        : AllClaims;
    public string ClaimsLabel => VisibleClaims.Any() ? "Claims and sources" : "No recorded claims.";
    public IEnumerable<object> Claims => VisibleClaims.Select(claim => new
    {
        claim.Claim,
        claim.Quote,
        claim.SourceId,
        Link = claim.SourceId is null ? "Unmatched" : $"View {claim.SourceId}  →",
        Linked = claim.SourceId is not null
    });

    public string Budget => _item is null ? string.Empty
        : $"Limits · {_item.Limits.MaxRequests} requests · {_item.Limits.MaxTools} tools · " +
            $"{_item.Limits.MaxTokens:N0} tokens · {_item.Limits.MaxMinutes} min";
    public string Coverage => _item is null || _item.Requests == _item.Timeline.Length ? string.Empty
        : "Some older requests have no recorded measurements.";
    public IEnumerable<object> Measurements => (_item?.Timeline ?? []).Select(entry => new
    {
        Sequence = $"#{entry.Number}",
        Phase = entry.Planning ? "Plan" : $"Step {entry.Step}",
        Time = entry.Duration is { } duration ? $"{duration.TotalSeconds:N2}s" : "Unfinished",
        Tokens = entry.Total is { } count ? $"{count:N0} tokens" : "Unknown",
        Breakdown = $"In {entry.Input?.ToString() ?? "?"} · Out {entry.Output?.ToString() ?? "?"}",
        Tools = $"{Count(entry.Tools, "tool")} · {Count(entry.ToolErrors, "error")}",
        Price = Cost(entry.EstimatedUsd)
    });

    private static string Count(int value, string label) => value == 1 ? $"1 {label}" : $"{value} {label}s";

    private static string Cost(decimal? value) => value.HasValue ? $"~${value.Value:F5}" : "Cost unknown";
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
                Select(value);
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
