using System.Collections.Immutable;
using Microsoft.Data.Sqlite;

namespace SimpleAgent.Hosting;

/// <summary>Reads committed task snapshots and applies atomic changes without executor recovery.</summary>
internal sealed class WorkRepository : IWorkRepository
{
    /// <summary>Reads committed task snapshots and applies atomic changes without executor recovery.</summary>
    /// <param name="database">Connection and schema management.</param>
    public WorkRepository(IWorkDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    /// <inheritdoc/>
    public WorkItem Read(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return _database.Execute(command => Read(command, name));
    }

    /// <inheritdoc/>
    public WorkListing ReadAll() => _database.Execute(command =>
    {
        command.CommandText = "SELECT name, body, generation, rowid FROM jobs ORDER BY updated DESC";
        using var rows = command.ExecuteReader();
        var items = ImmutableArray.CreateBuilder<WorkItem>();
        var unreadable = ImmutableArray.CreateBuilder<string>();
        while (rows.Read())
        {
            if (rows["name"] is not string name)
            {
                unreadable.Add(WorkSnapshotCodec.UnnamedRow(rows));
                continue;
            }
            try
            {
                items.Add(WorkSnapshotCodec.ReadStored(rows, name));
            }
            catch (InvalidDataException)
            {
                unreadable.Add(name);
            }
        }
        return new WorkListing(items.ToImmutable(), unreadable.ToImmutable());
    });

    /// <inheritdoc/>
    public WorkItem Create(WorkItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return _database.Execute(command =>
        {
            command.CommandText = """
                INSERT OR IGNORE INTO jobs(name,body,updated,generation) VALUES($name,$body,$updated,$generation)
                """;
            command.Parameters.AddWithValue("$name", item.Name);
            WorkSnapshotCodec.Bind(command, item);
            return command.ExecuteNonQuery() == 1 ? item : throw new InvalidOperationException("Task already exists.");
        });
    }

    /// <inheritdoc/>
    public WorkItem Change(string name, Func<WorkItem, WorkItem> change)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(change);
        return _database.Execute(command =>
        {
            using var transaction = command.Connection!.BeginTransaction();
            command.Transaction = transaction;
            var original = Read(command, name);
            var item = change(original) with
            {
                Updated = DateTimeOffset.UtcNow,
                Revision = checked(original.Revision + 1)
            };
            if (item.Name != name)
            {
                throw new InvalidDataException("A task cannot change its stored name.");
            }
            command.CommandText = """
                UPDATE jobs SET body=$body, updated=$updated, generation=$generation WHERE name=$name
                """;
            WorkSnapshotCodec.Bind(command, item);
            command.ExecuteNonQuery();
            transaction.Commit();
            return item;
        });
    }

    internal static WorkItem Read(SqliteCommand command, string name)
    {
        WorkItem.ValidateName(name);
        command.CommandText = "SELECT body,generation FROM jobs WHERE name=$name";
        command.Parameters.AddWithValue("$name", name);
        using var row = command.ExecuteReader();
        return row.Read() ? WorkSnapshotCodec.ReadStored(row, name)
            : throw new KeyNotFoundException("Task not found.");
    }

    private readonly IWorkDatabase _database;
}
