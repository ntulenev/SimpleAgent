using System.Collections.Immutable;

namespace SimpleAgent.Hosting;

/// <summary>Stores reviewed templates and their future triggers.</summary>
internal sealed class WorkScheduler : IWorkScheduler
{
    /// <summary>Stores reviewed templates and their future triggers.</summary>
    /// <param name="database">Connection and schema management.</param>
    public WorkScheduler(IWorkDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    /// <inheritdoc/>
    public void Schedule(WorkSchedule schedule, WorkItem template)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(template);
        _database.Execute(command =>
        {
            using var transaction = command.Connection!.BeginTransaction();
            command.Transaction = transaction;
            var current = WorkRepository.Read(command, schedule.Name);
            current.RequireCurrent(template);
            command.Parameters.Clear();
            command.CommandText = """
                INSERT INTO schedules(name,due,frequency,priority,body,generation,stamp)
                VALUES($name,$due,$frequency,$priority,$body,$generation,$stamp)
                ON CONFLICT(name) DO UPDATE SET due=excluded.due,frequency=excluded.frequency,
                priority=excluded.priority,body=excluded.body,generation=excluded.generation,
                stamp=excluded.stamp
                """;
            command.Parameters.AddWithValue("$name", schedule.Name);
            command.Parameters.AddWithValue("$due", schedule.Due.UtcTicks);
            command.Parameters.AddWithValue("$frequency", schedule.Frequency);
            command.Parameters.AddWithValue("$priority", schedule.Priority);
            command.Parameters.AddWithValue("$stamp", Guid.NewGuid().ToString("N"));
            WorkSnapshotCodec.Bind(command, current);
            int changes = command.ExecuteNonQuery();
            transaction.Commit();
            return changes;
        });
    }

    /// <inheritdoc/>
    public ScheduleListing InspectSchedules() => _database.Execute(command =>
    {
        command.CommandText = """
            SELECT name,due,frequency,priority,body,generation,stamp,rowid FROM schedules ORDER BY due,name
            """;
        using var reader = command.ExecuteReader();
        var rows = ImmutableArray.CreateBuilder<WorkSchedule>();
        var unreadable = ImmutableArray.CreateBuilder<string>();
        while (reader.Read())
        {
            if (WorkSnapshotCodec.ReadSchedule(reader) is { } entry)
            {
                rows.Add(entry.Trigger);
            }
            else
            {
                unreadable.Add(reader["name"] as string ?? WorkSnapshotCodec.UnnamedRow(reader));
            }
        }
        return new ScheduleListing(rows.ToImmutable(), unreadable.ToImmutable());
    });

    /// <inheritdoc/>
    public void Unschedule(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        _database.Execute(command =>
    {
        command.CommandText = "DELETE FROM schedules WHERE name=$name";
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteNonQuery();
    });
    }

    /// <inheritdoc/>
    public void Unschedule(WorkSchedule snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        int count = _database.Execute(command =>
        {
            command.CommandText = """
                DELETE FROM schedules WHERE name=$name AND stamp=$stamp AND due=$due
                    AND frequency=$frequency AND priority=$priority
                """;
            command.Parameters.AddWithValue("$name", snapshot.Name);
            command.Parameters.AddWithValue("$stamp", snapshot.Stamp ?? string.Empty);
            command.Parameters.AddWithValue("$due", snapshot.Due.UtcTicks);
            command.Parameters.AddWithValue("$frequency", snapshot.Frequency);
            command.Parameters.AddWithValue("$priority", snapshot.Priority);
            return command.ExecuteNonQuery();
        });
        if (count != 1)
        {
            throw new InvalidOperationException("The schedule changed. Refresh before removing it.");
        }
    }

    private readonly IWorkDatabase _database;
}
