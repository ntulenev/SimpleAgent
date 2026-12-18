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
        Refresh = new ChatCommand(_ => RefreshAsync(), () => true);
        Schedule = new ChatCommand(_ => WriteAsync(SaveAsync), () => CanSchedule);
        Remove = new ChatCommand(name => WriteAsync(async () =>
        {
            if (name is WorkSchedule template
                && _tasks.Confirm?.Invoke($"Remove future runs for {template.Name}?") == true)
            {
                await Task.Run(() => _store.Unschedule(template));
                await RefreshAsync();
            }
        }), () => _tasks.CanWrite);
        Open = new ChatCommand(value => value is WorkItem task && _tasks.Idle
            ? ShowTasksAsync(task.Name) : Task.CompletedTask, () => _tasks.Idle);
        Allow = new ChatCommand(item => WriteAsync(() => DecideAsync(item, true)), () => _tasks.CanWrite);
        Deny = new ChatCommand(item => WriteAsync(() => DecideAsync(item, false)), () => _tasks.CanWrite);
    }

    private Task WriteAsync(Func<Task> action) => _tasks.WriteAsync(() => TryAsync(action));

    private async Task DecideAsync(object? value, bool allow)
    {
        if (value is WorkItem { Approval: { Granted: null } approval } item
            && (!allow || _tasks.Confirm?.Invoke($"Allow one call to {approval.Tool} for {item.Name}?") == true))
        {
            await Task.Run(() => _store.Decide(item.Name, approval.Id, allow));
            await RefreshAsync();
        }
    }

    private async Task SaveAsync()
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
            await Task.Run(() => _store.Schedule(schedule, task));
            await RefreshAsync();
            if (Notice.Length == 0 && Automations)
            {
                Notice = "Saved. The separate worker must be running to process this schedule.";
            }
        }
    }

    private async Task TryAsync(Func<Task> action, CancellationToken token = default)
    {
        Notice = string.Empty;
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or KeyNotFoundException or System.Text.Json.JsonException
            or InvalidDataException)
        {
            if (!token.IsCancellationRequested)
            {
                Notice = ex.Message;
                if (Tasks)
                {
                    _tasks.ReportLoadError(Notice);
                }
            }
        }
        if (!token.IsCancellationRequested)
        {
            Notify();
        }
    }

    internal void Notify()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        Schedule.Refresh();
        Open.Refresh();
        Allow.Refresh();
        Deny.Refresh();
        Remove.Refresh();
    }

    internal Task ShowTasksAsync(string? name = null)
    {
        _page = TASKS;
        Notify();
        return RefreshAsync(name);
    }

    internal Task RefreshAsync(string? name = null)
    {
        if (_stopped)
        {
            return Task.CompletedTask;
        }
        CancelRefresh();
        var operation = new CancellationTokenSource();
        _refresh = operation;
        Loading = LoadAsync(operation, name);
        _drain = _drain.IsCompleted ? Loading : Task.WhenAll(_drain, Loading);
        return Loading;
    }

    internal void ApplyChange(WorkItem updated)
    {
        _items = [.. _items.Select(item => item.Name == updated.Name ? updated : item)];
        Notify();
    }

    internal void CancelRefresh() => _refresh?.Cancel();

    internal Task StopAsync()
    {
        _stopped = true;
        CancelRefresh();
        return _drain;
    }

    private async Task LoadAsync(CancellationTokenSource operation, string? name)
    {
        using (operation)
        {
            var token = operation.Token;
            string page = Page;
            try
            {
                await TryAsync(async () =>
                {
                    var snapshot = await Task.Run(() => Read(page, token), token);
                    token.ThrowIfCancellationRequested();
                    _items = snapshot.Tasks.Items;
                    Schedules = snapshot.Schedules.Items;
                    ResourcesText = snapshot.Resources;
                    if (!snapshot.Tasks.Unreadable.IsEmpty)
                    {
                        Notice = "Unreadable saved tasks: " + string.Join(", ", snapshot.Tasks.Unreadable);
                    }
                    if (!snapshot.Schedules.Unreadable.IsEmpty)
                    {
                        string warning = "Unreadable schedules: " + string.Join(", ", snapshot.Schedules.Unreadable);
                        Notice = Notice.Length == 0 ? warning : Notice + Environment.NewLine + warning;
                    }
                    if (Tasks)
                    {
                        _tasks.Apply(snapshot.Tasks, name);
                    }
                }, token);
            }
            finally
            {
                if (_refresh == operation)
                {
                    _refresh = null;
                }
            }
        }
    }

    private (WorkListing Tasks, ScheduleListing Schedules, string Resources) Read(string page, CancellationToken token)
    {
        var listing = _store.Inspect();
        token.ThrowIfCancellationRequested();
        var schedules = _store.InspectSchedules();
        token.ThrowIfCancellationRequested();
        string resources = string.Empty;
        if (page is KNOWLEDGE or SKILLS)
        {
            var entries = _tasks.Libraries.Read();
            resources = string.Join("\n\n", entries.Select(entry => page == SKILLS
                ? $"{entry.Name}\n{entry.Skill ?? "No skill selected"}"
                : $"{entry.Name}\n{string.Join("\n", entry.Documents.Select(Path.GetFileName))}"));
        }
        return (listing, schedules, resources);
    }

    internal Task Loading { get; private set; } = Task.CompletedTask;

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
                Notify();
                _ = RefreshAsync();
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
    public bool CanSchedule => _tasks.Idle && !_tasks.Editing && _tasks.Selected?.CanSchedule == true;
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
    private CancellationTokenSource? _refresh;
    private bool _stopped;
    private Task _drain = Task.CompletedTask;
    private string _page = TASKS;
    private IReadOnlyList<WorkItem> _items = [];
    private readonly IWorkStore _store;
    private readonly TasksViewModel _tasks;
}
