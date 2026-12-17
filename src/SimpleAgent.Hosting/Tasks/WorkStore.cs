using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace SimpleAgent.Hosting;

/// <summary>Serializes state changes in SQLite and excludes duplicate executors across processes.</summary>
internal sealed class WorkStore : IWorkStore
{
    /// <summary>Initializes storage without opening the task database.</summary>
    /// <param name="options">The validated local storage and budget settings.</param>
    public WorkStore(IOptions<WorkOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _root = options.Value.Root;
        _limits = options.Value;
    }

    /// <inheritdoc/>
    public IReadOnlyList<WorkItem> List() => Inspect().Items;

    /// <inheritdoc/>
    public WorkListing Inspect()
    {
        var listing = Execute(command =>
        {
            command.CommandText = "SELECT name, body FROM jobs ORDER BY updated DESC";
            using var rows = command.ExecuteReader();
            var items = ImmutableArray.CreateBuilder<WorkItem>();
            var unreadable = ImmutableArray.CreateBuilder<string>();
            while (rows.Read())
            {
                string name = rows.GetString(0);
                string body = rows.GetString(1);
                try
                {
                    items.Add(Decode(body, name));
                }
                catch (InvalidDataException)
                {
                    unreadable.Add(name);
                }
            }
            return new WorkListing(items.ToImmutable(), unreadable.ToImmutable());
        });
        // Recovery can write to SQLite. Close the reader first and propagate any storage failures.
        return listing with { Items = [.. listing.Items.Select(Recover)] };
    }

    /// <inheritdoc/>
    public WorkItem Get(string name) => Recover(Execute(command => Read(command, name)));

    private WorkItem Recover(WorkItem snapshot)
    {
        if (!snapshot.Active)
        {
            return snapshot;
        }
        FileStream lease;
        try
        {
            lease = Acquire(snapshot.Name);
        }
        catch (InvalidOperationException)
        {
            return snapshot;
        }
        using (lease)
        {
            return Change(snapshot.Name, current => current.Active
                ? current with { State = WorkState.Paused, Approval = null, Error = "Interrupted" } : current);
        }
    }

    /// <inheritdoc/>
    public WorkItem Pause(string name) => Change(name, item => item.Active
        ? item with { State = WorkState.Pausing } : throw new InvalidOperationException("The task is not running."));

    /// <inheritdoc/>
    public WorkItem Cancel(string name) => Change(name, item => item.State is WorkState.Completed or WorkState.Cancelled
        ? throw new InvalidOperationException("The task has already ended.") : item with
        {
            State = WorkState.Cancelled,
            Approval = null
        });

    /// <inheritdoc/>
    public WorkItem Edit(string name, IEnumerable<string> pending)
    {
        ArgumentNullException.ThrowIfNull(pending);
        using var lease = Acquire(name);
        return Change(name, item =>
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
        using var lease = Acquire(snapshot.Name);
        return Change(snapshot.Name, item =>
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
    public WorkItem Decide(string name, Guid id, bool approve) => Change(name, item =>
        item is { Active: true, Approval: { Granted: null } request } && request.Id == id
            ? item with { Approval = request with { Granted = approve } }
            : throw new InvalidOperationException("The approval is no longer pending."));

    FileStream IWorkStore.Acquire(string name) => Acquire(name);

    private FileStream Acquire(string name)
    {
        WorkItem.ValidateName(name);
        Directory.CreateDirectory(_root);
        try
        {
            return new FileStream(Path.Combine(_root, $"job-{name}.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException error)
        {
            throw new InvalidOperationException("Another executor holds this task.", error);
        }
    }

    WorkItem IWorkStore.Create(WorkItem item) => Execute(command =>
    {
        command.CommandText = "INSERT OR IGNORE INTO jobs(name,body,updated) VALUES($name,$body,$updated)";
        command.Parameters.AddWithValue("$name", item.Name);
        Bind(command, item);
        return command.ExecuteNonQuery() == 1 ? item : throw new InvalidOperationException("Task already exists.");
    });

    WorkItem IWorkStore.Change(string name, Func<WorkItem, WorkItem> change) => Change(name, change);

    private WorkItem Change(string name, Func<WorkItem, WorkItem> change) => Execute(command =>
    {
        using var transaction = command.Connection!.BeginTransaction();
        command.Transaction = transaction;
        var item = change(Read(command, name)) with { Updated = DateTimeOffset.UtcNow };
        command.CommandText = "UPDATE jobs SET body=$body, updated=$updated WHERE name=$name";
        Bind(command, item);
        command.ExecuteNonQuery();
        transaction.Commit();
        return item;
    });

    private static WorkItem Read(SqliteCommand command, string name)
    {
        WorkItem.ValidateName(name);
        command.CommandText = "SELECT body FROM jobs WHERE name=$name";
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteScalar() is string json ? Decode(json, name)
            : throw new KeyNotFoundException("Task not found.");
    }

    private static WorkItem Decode(string json, string name)
    {
        try
        {
            var item = JsonSerializer.Deserialize<WorkItem>(json);
            if (item is null || item.Name != name || !MemoryOptions.IsProfileName(name)
                || item.Limits is null || item.Steps.IsDefault || item.Results.IsDefault
                || item.Results.Length > item.Steps.Length || !Enum.IsDefined(item.State))
            {
                throw new InvalidDataException("Invalid saved task.");
            }
            return item;
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        {
            throw new InvalidDataException("Invalid saved task.", error);
        }
    }

    private static void Bind(SqliteCommand command, WorkItem item)
    {
        command.Parameters.AddWithValue("$body", JsonSerializer.Serialize(item));
        command.Parameters.AddWithValue("$updated", item.Updated.UtcTicks);
    }

    /// <inheritdoc/>
    public void Schedule(WorkSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        schedule.Validate();
        using var lease = Acquire(schedule.Name);
        var template = GetForSchedule(schedule.Name);
        Execute(command =>
        {
            command.CommandText = """
                INSERT INTO schedules(name,due,frequency,priority,body) VALUES($name,$due,$frequency,$priority,$body)
                ON CONFLICT(name) DO UPDATE SET due=excluded.due,frequency=excluded.frequency,
                priority=excluded.priority,body=excluded.body
                """;
            command.Parameters.AddWithValue("$name", schedule.Name);
            command.Parameters.AddWithValue("$due", schedule.Due.UtcTicks);
            command.Parameters.AddWithValue("$frequency", schedule.Frequency);
            command.Parameters.AddWithValue("$priority", schedule.Priority);
            command.Parameters.AddWithValue("$body", JsonSerializer.Serialize(template));
            return command.ExecuteNonQuery();
        });
    }

    private WorkItem GetForSchedule(string name)
    {
        var item = Get(name);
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
    public IReadOnlyList<WorkSchedule> Schedules() => Execute(command =>
    {
        command.CommandText = "SELECT name,due,frequency,priority FROM schedules ORDER BY due,name";
        using var reader = command.ExecuteReader();
        var rows = new List<WorkSchedule>();
        while (reader.Read())
        {
            rows.Add(Trigger(reader));
        }
        return rows;
    });

    private static WorkSchedule Trigger(SqliteDataReader row) => new(row.GetString(row.GetOrdinal("name")),
        new DateTimeOffset(row.GetInt64(row.GetOrdinal("due")), TimeSpan.Zero),
        row.GetString(row.GetOrdinal("frequency")), row.GetInt32(row.GetOrdinal("priority")));

    /// <inheritdoc/>
    public void Unschedule(string name) => Execute(command =>
    {
        command.CommandText = "DELETE FROM schedules WHERE name=$name";
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteNonQuery();
    });

    bool IWorkStore.HasDue(DateTimeOffset now, ScheduleTarget target) => Execute(command =>
    {
        command.CommandText = $"""
            SELECT 1 FROM schedules WHERE due <= $now AND json_extract(body,'$.Provider') = $provider
            AND json_extract(body,'$.Model') = $model AND json_extract(body,'$.AccountId') IS NOT NULL
            AND json_type(body,'$.Policy') = 'object'
            AND {COMPATIBLE} LIMIT 1
            """;
        command.Parameters.AddWithValue("$now", now.UtcTicks);
        BindCapabilities(command, target);
        command.Parameters.AddWithValue("$provider", target.Owner.Provider);
        command.Parameters.AddWithValue("$model", target.Owner.Model);
        return command.ExecuteScalar() is not null;
    });

    WorkItem? IWorkStore.Take(DateTimeOffset now, ScheduleTarget? target) => Execute<WorkItem?>(command =>
    {
        using var transaction = command.Connection!.BeginTransaction();
        command.Transaction = transaction;
        var day = now.UtcDateTime.Date;
        var month = day.AddDays(1 - day.Day);
        command.CommandText = """
            SELECT MIN($daily - COALESCE(SUM(CASE WHEN started >= $day THEN calls ELSE 0 END),0),
                       $monthly - COALESCE(SUM(calls),0)) FROM reservations WHERE started >= $month
            """;
        command.Parameters.AddWithValue("$daily", _limits.DailyRequests);
        command.Parameters.AddWithValue("$monthly", _limits.MonthlyRequests);
        command.Parameters.AddWithValue("$day", day.Ticks);
        command.Parameters.AddWithValue("$month", month.Ticks);
        long available = (long)command.ExecuteScalar()!;
        command.Parameters.Clear();
        command.CommandText = $"""
            SELECT * FROM schedules WHERE due <= $now
            AND MIN(json_extract(body,'$.Limits.MaxRequests'), $cap) <= $available
            AND ($provider IS NULL OR (json_extract(body,'$.Provider') = $provider
                AND json_extract(body,'$.Model') = $model))
            AND json_type(body,'$.Policy') = 'object'
            AND {COMPATIBLE}
            AND json_extract(body,'$.AccountId') IS $owner
            AND (json_extract(body,'$.Provider') <> $codex OR $owner IS NOT NULL)
            ORDER BY priority DESC,due,name LIMIT 1
            """;
        command.Parameters.AddWithValue("$now", now.UtcTicks);
        command.Parameters.AddWithValue("$cap", _limits.MaxRequests);
        command.Parameters.AddWithValue("$available", available);
        BindCapabilities(command, target);
        command.Parameters.AddWithValue("$provider", (object?)target?.Owner.Provider ?? DBNull.Value);
        command.Parameters.AddWithValue("$model", (object?)target?.Owner.Model ?? DBNull.Value);
        command.Parameters.AddWithValue("$owner", (object?)target?.Owner.AccountId ?? DBNull.Value);
        command.Parameters.AddWithValue("$codex", ProviderIdentity.CODEX);
        WorkSchedule trigger;
        WorkItem template;
        using (var row = command.ExecuteReader())
        {
            if (!row.Read())
            {
                return null;
            }
            trigger = Trigger(row);
            template = Decode(row.GetString(row.GetOrdinal("body")), trigger.Name);
        }
        var item = template with
        {
            Name = $"run-{Guid.NewGuid():N}",
            ScheduledBy = trigger.Name,
            Limits = template.Limits.Restrict(_limits),
            Updated = now,
            Requests = 0,
            Tokens = 0,
            Tools = 0,
            Timeline = [],
            Elapsed = TimeSpan.Zero,
            Repairs = 0,
            Replans = 0,
            Rejections = 0,
            ReviewPlan = false,
            Error = null,
            Failure = null
        };
        var next = trigger.Next(now);
        command.Parameters.Clear();
        command.CommandText = next.HasValue
            ? "UPDATE schedules SET due=$due WHERE name=$template" : "DELETE FROM schedules WHERE name=$template";
        command.Parameters.AddWithValue("$template", trigger.Name);
        if (next.HasValue)
        {
            command.Parameters.AddWithValue("$due", next.Value.UtcTicks);
        }
        command.ExecuteNonQuery();
        command.Parameters.Clear();
        command.CommandText = """
            INSERT INTO jobs(name,body,updated) VALUES($name,$body,$updated);
            INSERT INTO reservations(name,started,calls) VALUES($name,$updated,$calls);
            """;
        command.Parameters.AddWithValue("$name", item.Name);
        command.Parameters.AddWithValue("$calls", item.Limits.MaxRequests);
        Bind(command, item);
        command.ExecuteNonQuery();
        transaction.Commit();
        return item;
    });

    void IWorkStore.Settle(WorkItem result) => Execute(command =>
    {
        command.CommandText = "UPDATE reservations SET calls=$calls WHERE name=$name";
        command.Parameters.AddWithValue("$calls", result.Requests);
        command.Parameters.AddWithValue("$name", result.Name);
        return command.ExecuteNonQuery();
    });

    private T Execute<T>(Func<SqliteCommand, T> operation)
    {
        Directory.CreateDirectory(_root);
        try
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(_root, "tasks-v1.sqlite"),
                Pooling = false
            }.ConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS jobs(name TEXT PRIMARY KEY,body TEXT NOT NULL,updated INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS schedules(name TEXT PRIMARY KEY,due INTEGER NOT NULL,
                    frequency TEXT NOT NULL,priority INTEGER NOT NULL,body TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS reservations(name TEXT PRIMARY KEY,
                    started INTEGER NOT NULL,calls INTEGER NOT NULL);
                """;
            command.ExecuteNonQuery();
            return operation(command);
        }
        catch (SqliteException error)
        {
            throw new IOException("Cannot access the task database.", error);
        }
    }

    private static void BindCapabilities(SqliteCommand command, ScheduleTarget? target)
    {
        command.Parameters.AddWithValue("$workflow", target?.Workflow ?? false);
        command.Parameters.AddWithValue("$files", target?.Files ?? true);
        command.Parameters.AddWithValue("$mcp", target?.Mcp ?? true);
    }

    private const string COMPATIBLE = """
        ($workflow = 0 OR json_extract(body,'$.Route') IS NULL)
        AND ($files OR COALESCE(json_array_length(body,'$.Files'), 0) = 0)
        AND ($mcp OR json_extract(body,'$.ConnectorId') IS NULL)
        """;
    private readonly WorkOptions _limits;
    private readonly string _root;
}
