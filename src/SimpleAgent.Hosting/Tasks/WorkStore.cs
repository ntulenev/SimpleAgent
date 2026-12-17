using System.Collections.Immutable;
using Microsoft.Extensions.Options;

namespace SimpleAgent.Hosting;

/// <summary>Applies user actions and recovers interrupted tasks when presenting saved state.</summary>
internal sealed class WorkStore : IWorkStore
{
    /// <summary>Coordinates task actions without opening the task database.</summary>
    /// <param name="options">Worker reservation limits.</param>
    /// <param name="repository">Committed snapshots.</param>
    /// <param name="lease">Exclusive execution rights.</param>
    /// <param name="scheduler">Future triggers.</param>
    /// <param name="dispatcher">Run selection and quota settlement.</param>
    public WorkStore(IOptions<WorkOptions> options, IWorkRepository repository, IWorkLease lease,
        IWorkScheduler scheduler, IWorkDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _limits = options.Value;
        _repository = repository;
        _lease = lease;
        _scheduler = scheduler;
        _dispatcher = dispatcher;
    }

    /// <inheritdoc/>
    public IReadOnlyList<WorkItem> List() => Inspect().Items;

    /// <inheritdoc/>
    public WorkListing Inspect()
    {
        var listing = _repository.ReadAll();
        // Recovery can write to SQLite. Close the reader first and propagate any storage failures.
        return listing with { Items = [.. listing.Items.Select(Recover)] };
    }

    /// <inheritdoc/>
    public WorkItem Get(string name) => Recover(_repository.Read(name));

    private WorkItem Recover(WorkItem snapshot)
    {
        if (!snapshot.Active)
        {
            return snapshot;
        }
        IDisposable lease;
        try
        {
            lease = _lease.Acquire(snapshot.Name);
        }
        catch (InvalidOperationException)
        {
            return snapshot;
        }
        using (lease)
        {
            return _repository.Change(snapshot.Name, current => current.Active
                ? current with { State = WorkState.Paused, Approval = null, Error = "Interrupted" } : current);
        }
    }

    /// <inheritdoc/>
    public WorkItem Pause(string name) => _repository.Change(name, item => item.Active
        ? item with { State = WorkState.Pausing } : throw new InvalidOperationException("The task is not running."));

    /// <inheritdoc/>
    public WorkItem Cancel(string name) => _repository.Change(name, item =>
        item.State is WorkState.Completed or WorkState.Cancelled
        ? throw new InvalidOperationException("The task has already ended.") : item with
        {
            State = WorkState.Cancelled,
            Approval = null
        });

    /// <inheritdoc/>
    public WorkItem Edit(string name, IEnumerable<string> pending)
    {
        ArgumentNullException.ThrowIfNull(pending);
        using var lease = _lease.Acquire(name);
        return _repository.Change(name, item =>
        {
            var steps = item.Steps.Take(item.Results.Length).Concat(pending).ToImmutableArray();
            WorkItem.ValidateSteps(steps);
            WorkGraph.Validate(item, steps);
            if (item.State is not (WorkState.Paused or WorkState.Failed or WorkState.NeedsReview)
                || steps.Length <= item.Results.Length)
            {
                throw new InvalidOperationException("Edit a stopped task with at least one pending step.");
            }
            return item with
            {
                Steps = steps,
                State = WorkState.Paused,
                ReviewPlan = false,
                FixedOperands = true,
                Error = null,
                Failure = null,
                PendingDraft = null,
                Route = item.Route?.Strategy == WorkStrategy.Single ? null : item.Route,
                Buffered = []
            };
        });
    }

    /// <inheritdoc/>
    public WorkItem Answer(WorkItem snapshot, string answer)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(answer);
        if (answer.Length > WorkItem.MAX_GOAL_LENGTH)
        {
            throw new ArgumentException("Use up to 4000 characters.", nameof(answer));
        }
        using var lease = _lease.Acquire(snapshot.Name);
        return _repository.Change(snapshot.Name, item =>
        {
            if (item.Question is not { } question || question != snapshot.Question || item.Updated != snapshot.Updated
                || item.Requests != snapshot.Requests)
            {
                throw new InvalidOperationException("Refresh the task before answering a pending question.");
            }
            var reply = new WorkReply(item.Results.Length + 1, question, answer.Trim());
            return item with
            {
                State = WorkState.Paused,
                Replies = item.Replies.Add(reply),
                PendingDraft = null,
                Error = null
            };
        });
    }

    /// <inheritdoc/>
    public WorkItem Decide(string name, Guid id, bool approve) => _repository.Change(name, item =>
        item is { Active: true, Approval: { Granted: null } request } && request.Id == id
            ? item with { Approval = request with { Granted = approve } }
            : throw new InvalidOperationException("The approval is no longer pending."));

    /// <inheritdoc/>
    public void Schedule(WorkSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        schedule.Validate();
        using var lease = _lease.Acquire(schedule.Name);
        var template = GetForSchedule(schedule.Name);
        _scheduler.Schedule(schedule, template);
    }

    private WorkItem GetForSchedule(string name)
    {
        var item = _repository.Read(name);
        if (item.Provider == ProviderIdentity.CODEX && item.AccountId is null)
        {
            throw new InvalidOperationException("Bind the legacy Codex task to its owner before scheduling.");
        }
        if (item.Policy is null)
        {
            throw new InvalidOperationException("Replan and review this legacy task before scheduling.");
        }
        if (item.State != WorkState.Paused || item.Steps.IsEmpty || !item.Results.IsEmpty || !item.Buffered.IsEmpty
            || item.PendingDraft is not null || item.ScheduledBy is not null || item.MissingUsage)
        {
            throw new InvalidOperationException("Schedule a paused plan before executing its first step.");
        }
        if (Math.Min(item.Limits.MaxRequests, _limits.MaxRequests)
            > Math.Min(_limits.DailyRequests, _limits.MonthlyRequests))
        {
            throw new InvalidOperationException("The task reservation exceeds the configured worker budget.");
        }
        return item;
    }

    /// <inheritdoc/>
    public IReadOnlyList<WorkSchedule> Schedules() => InspectSchedules().Items;

    /// <inheritdoc/>
    public ScheduleListing InspectSchedules() => _scheduler.InspectSchedules();

    /// <inheritdoc/>
    public void Unschedule(string name) => _scheduler.Unschedule(name);

    IDisposable IWorkStore.Acquire(string name) => _lease.Acquire(name);
    WorkItem IWorkStore.Create(WorkItem item) => _repository.Create(item);
    WorkItem IWorkStore.Change(string name, Func<WorkItem, WorkItem> change) => _repository.Change(name, change);
    bool IWorkStore.HasDue(DateTimeOffset now, ScheduleTarget target) => _dispatcher.HasDue(now, target);
    WorkItem? IWorkStore.Take(DateTimeOffset now, ScheduleTarget? target) => _dispatcher.Take(now, target);
    void IWorkStore.Settle(WorkItem result) => _dispatcher.Settle(result);

    private readonly WorkOptions _limits;
    private readonly IWorkRepository _repository;
    private readonly IWorkLease _lease;
    private readonly IWorkScheduler _scheduler;
    private readonly IWorkDispatcher _dispatcher;
}
