using System.ComponentModel;
using System.Globalization;
using System.IO;
using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Shows queue controls, pending decisions, resources and aggregate usage without starting a worker.</summary>
internal sealed class DashboardModel : INotifyPropertyChanged
{
    internal DashboardModel(IWorkStore store, TasksViewModel tasks)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(tasks);
        _store = store;
        _tasks = tasks;
        Refresh = new ChatCommand(_ => Load(), () => true);
        Schedule = new ChatCommand(_ => Try(Save), () => CanSchedule);
        Remove = new ChatCommand(name => Try(() =>
        {
            if (name is string template && _tasks.Confirm?.Invoke($"Remove future runs for {template}?") == true)
            {
                _store.Unschedule(template);
                Load();
            }
        }), () => true);
        Open = new ChatCommand(value => Try(() =>
        {
            if (value is WorkItem task && _tasks.Idle)
            {
                Page = TASKS;
                _tasks.Selected = _store.Get(task.Name);
            }
        }), () => _tasks.Idle);
        Allow = new ChatCommand(item => Try(() => Decide(item, true)), () => true);
        Deny = new ChatCommand(item => Try(() => Decide(item, false)), () => true);
    }

    private void Decide(object? value, bool allow)
    {
        if (value is WorkItem { Approval: { Granted: null } approval } item
            && (!allow || _tasks.Confirm?.Invoke($"Allow one call to {approval.Tool} for {item.Name}?") == true))
        {
            _store.Decide(item.Name, approval.Id, allow);
            Load();
        }
    }

    private void Save()
    {
        if (!DateTimeOffset.TryParseExact(Due, UTC, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var first) || !int.TryParse(Priority, out int priority))
        {
            Notice = "Enter a UTC time as yyyy-MM-dd HH:mm and a priority from 0 to 9.";
            return;
        }
        var task = _tasks.Selected!;
        var schedule = new WorkSchedule(task.Name, first, Frequency, priority);
        if (_tasks.Confirm?.Invoke($"Schedule {task.Name} ({Frequency}) for {Due} UTC? " +
            "This replaces its trigger and authorizes paid runs when the worker is running.") == true)
        {
            _store.Schedule(schedule);
            Load();
            Notice = "Saved. The separate worker must be running to process this schedule.";
        }
    }

    private void Try(Action action)
    {
        Notice = string.Empty;
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or KeyNotFoundException or System.Text.Json.JsonException
            or InvalidDataException)
        {
            Notice = ex.Message;
        }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        Schedule.Refresh();
        Open.Refresh();
    }

    private void Load() => Try(() =>
    {
        var listing = _store.Inspect();
        _items = listing.Items;
        if (!listing.Unreadable.IsEmpty)
        {
            Notice = "Unreadable saved tasks: " + string.Join(", ", listing.Unreadable);
        }
        var schedules = _store.InspectSchedules();
        Schedules = schedules.Items;
        if (!schedules.Unreadable.IsEmpty)
        {
            var warning = "Unreadable schedules: " + string.Join(", ", schedules.Unreadable);
            Notice = listing.Unreadable.IsEmpty ? warning : Notice + Environment.NewLine + warning;
        }
        if (Resources)
        {
            var entries = _tasks.Libraries.Read();
            ResourcesText = string.Join("\n\n", entries.Select(entry => Page == SKILLS
                ? $"{entry.Name}\n{entry.Skill ?? "No skill selected"}"
                : $"{entry.Name}\n{string.Join("\n", entry.Documents.Select(Path.GetFileName))}"));
        }
    });

    public event PropertyChangedEventHandler? PropertyChanged;
    public ChatCommand Refresh { get; }
    public ChatCommand Schedule { get; }
    public ChatCommand Remove { get; }
    public ChatCommand Open { get; }
    public ChatCommand Allow { get; }
    public ChatCommand Deny { get; }
    public IReadOnlyList<string> Pages { get; } =
        [TASKS, AUTOMATIONS, APPROVALS, KNOWLEDGE, SKILLS, CONNECTORS, USAGE];
    public string Page
    {
        get => _page;
        set
        {
            if (_page != value && Pages.Contains(value))
            {
                _page = value;
                Load();
                if (Tasks && _tasks.Idle && !_tasks.Editing && !_tasks.Creating)
                {
                    _tasks.Refresh.Execute(null);
                }
            }
        }
    }

    public bool Tasks => Page == TASKS;
    public bool Other => !Tasks;
    public bool Automations => Page == AUTOMATIONS;
    public bool Approvals => Page == APPROVALS;
    public bool Resources => Page is KNOWLEDGE or SKILLS;
    public bool Connectors => Page == CONNECTORS;
    public bool Usage => Page == USAGE;
    public string Notice { get; private set; } = string.Empty;
    public string ResourcesText { get; private set; } = string.Empty;
    public string Due { get; set; } = DateTimeOffset.UtcNow.AddHours(1).ToString(UTC, CultureInfo.InvariantCulture);
    public IReadOnlyList<string> Frequencies => WorkSchedule.Frequencies;
    public string Frequency { get; set; } = WorkSchedule.DEFAULT_FREQUENCY;
    public string Priority { get; set; } = "5";
    public bool CanSchedule => _tasks.Idle && !_tasks.Editing && _tasks.Selected is
    {
        State: WorkState.Paused, Results.IsEmpty: true, Steps.IsEmpty: false, ScheduledBy: null,
        PendingDraft: null, Buffered.IsEmpty: true
    };
    public string Template => CanSchedule ? $"Schedule {_tasks.Selected!.Name}" :
        "Select a paused plan in Tasks before running its first step.";
    public IReadOnlyList<WorkSchedule> Schedules { get; private set; } = [];
    public IEnumerable<WorkItem> Pending => _items.Where(item => item.Approval is { Granted: null });
    public string Description => Page switch
    {
        AUTOMATIONS => "UTC schedules · Start the separate worker with SimpleAgent task worker.",
        APPROVALS => Pending.Any() ? "Inspect the exact arguments before allowing a single call."
            : "No MCP calls are waiting for approval.",
        KNOWLEDGE => "Manage searchable documents in Library. Select a library for each new task.",
        SKILLS => "Preview trusted skill manifests in Library before applying them to a task.",
        CONNECTORS => "Chat uses its own connections. Task connectors require SimpleAgent__Tasks__McpConfig.",
        USAGE => "Totals across saved tasks. Estimates exclude charges with incomplete pricing.",
        _ => string.Empty
    };
    private string Cost => _items.Any(item => item.EstimatedUsd.HasValue)
        ? $"~USD {_items.Sum(item => item.EstimatedUsd):F5} ({_items.Count(i => i.EstimatedUsd.HasValue)} priced)"
        : "Cost unknown";

    private static string Count(long value, string label) => value == 1 ? $"1 {label}" : $"{value:N0} {label}s";

    public string Totals =>
        $"{Count(_items.Count, "task")}   ·   {Count(_items.Sum(i => (long)i.Requests), "request")}   ·   " +
        $"{Count(_items.Sum(i => i.Tokens), "token")}   ·   {Cost}";
    public IEnumerable<object> Runs => _items.Select(item => new
    {
        Item = item,
        item.Name,
        Status = item.State.ToString(),
        Source = item.ScheduledBy is null ? "Manual" : $"Scheduled · {item.ScheduledBy}",
        Usage = $"{Count(item.Requests, "request")} · {Count(item.Tokens, "token")}",
        Price = item.EstimatedUsd is { } cost ? $"~USD {cost:F5}" : "Unknown"
    });

    private const string UTC = "yyyy-MM-dd HH:mm";
    private const string TASKS = "Tasks";
    private const string AUTOMATIONS = "Automations";
    private const string APPROVALS = "Approvals";
    private const string KNOWLEDGE = "Knowledge";
    private const string SKILLS = "Skills";
    private const string CONNECTORS = "Connectors";
    private const string USAGE = "Usage";
    private string _page = TASKS;
    private IReadOnlyList<WorkItem> _items = [];
    private readonly IWorkStore _store;
    private readonly TasksViewModel _tasks;
}
