using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace SimpleAgent.Hosting;

/// <summary>Claims compatible runs atomically with trigger advancement and quota reservation.</summary>
internal sealed class WorkDispatcher : IWorkDispatcher
{
    /// <summary>Claims compatible runs atomically with trigger advancement and quota reservation.</summary>
    /// <param name="database">Shared task database.</param>
    /// <param name="options">Local task storage and limits.</param>
    public WorkDispatcher(IWorkDatabase database, IOptions<WorkOptions> options)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(options);
        _database = database;
        _limits = options.Value;
    }

    /// <inheritdoc/>
    public bool HasDue(DateTimeOffset now, ScheduleTarget target) => _database.Execute(command =>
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

    /// <inheritdoc/>
    public WorkItem? Take(DateTimeOffset now, ScheduleTarget? target) => _database.Execute<WorkItem?>(command =>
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
            trigger = WorkSnapshotCodec.Trigger(row);
            template = WorkSnapshotCodec.Decode(row.GetString(row.GetOrdinal("body")), trigger.Name);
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
        WorkSnapshotCodec.Bind(command, item);
        command.ExecuteNonQuery();
        transaction.Commit();
        return item;
    });

    /// <inheritdoc/>
    public void Settle(WorkItem result) => _database.Execute(command =>
    {
        command.CommandText = "UPDATE reservations SET calls=$calls WHERE name=$name";
        command.Parameters.AddWithValue("$calls", result.Requests);
        command.Parameters.AddWithValue("$name", result.Name);
        return command.ExecuteNonQuery();
    });

    private static void BindCapabilities(SqliteCommand command, ScheduleTarget? target)
    {
        command.Parameters.AddWithValue("$workflow", target?.Workflow ?? false);
        command.Parameters.AddWithValue("$files", target?.Files ?? true);
        command.Parameters.AddWithValue("$connector", (object?)target?.ConnectorId ?? DBNull.Value);
    }

    private const string COMPATIBLE = """
        ($workflow = 0 OR json_extract(body,'$.Route') IS NULL)
        AND ($files OR COALESCE(json_array_length(body,'$.Files'), 0) = 0)
        AND (json_extract(body,'$.ConnectorId') IS NULL OR json_extract(body,'$.ConnectorId') = $connector)
        """;

    private readonly IWorkDatabase _database;
    private readonly WorkOptions _limits;
}
