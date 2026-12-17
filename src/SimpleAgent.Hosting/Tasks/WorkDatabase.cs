using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace SimpleAgent.Hosting;

/// <summary>Opens the task database and ensures the shared schema exists.</summary>
internal sealed class WorkDatabase : IWorkDatabase
{
    /// <summary>Opens the task database and ensures the shared schema exists.</summary>
    /// <param name="options">Local task storage and limits.</param>
    public WorkDatabase(IOptions<WorkOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _root = options.Value.Root;
    }

    /// <inheritdoc/>
    public T Execute<T>(Func<SqliteCommand, T> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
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
            Upgrade(command);
            return operation(command);
        }
        catch (SqliteException error)
        {
            throw new IOException("Cannot access the task database.", error);
        }
    }

    private static void Upgrade(SqliteCommand command)
    {
        if (SupportedVersion(command) == TRIGGER_SCHEMA)
        {
            return;
        }
        using var transaction = command.Connection!.BeginTransaction();
        command.Transaction = transaction;
        long version = SupportedVersion(command);
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS jobs(name TEXT PRIMARY KEY,body TEXT NOT NULL,updated INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS schedules(name TEXT PRIMARY KEY,due INTEGER NOT NULL,
                frequency TEXT NOT NULL,priority INTEGER NOT NULL,body TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS reservations(name TEXT PRIMARY KEY,
                started INTEGER NOT NULL,calls INTEGER NOT NULL);
            """;
        command.ExecuteNonQuery();
        if (version < SNAPSHOT_SCHEMA)
        {
            command.CommandText = $"""
                ALTER TABLE jobs ADD COLUMN generation INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE schedules ADD COLUMN generation INTEGER NOT NULL DEFAULT 0;
                UPDATE jobs SET generation = CASE WHEN json_valid(body)
                    THEN coalesce(json_extract(body, '$.SchemaVersion'), 0) ELSE 0 END;
                UPDATE schedules SET generation = CASE WHEN json_valid(body)
                    THEN coalesce(json_extract(body, '$.SchemaVersion'), 0) ELSE 0 END;
                PRAGMA user_version = {SNAPSHOT_SCHEMA};
                """;
            command.ExecuteNonQuery();
        }
        if (version < TRIGGER_SCHEMA)
        {
            command.CommandText = $"""
                ALTER TABLE schedules ADD COLUMN stamp TEXT;
                UPDATE schedules SET stamp=hex(randomblob(16));
                PRAGMA user_version = {TRIGGER_SCHEMA};
                """;
            command.ExecuteNonQuery();
        }
        transaction.Commit();
        command.Transaction = null;
    }

    private static long SupportedVersion(SqliteCommand command)
    {
        command.CommandText = "PRAGMA user_version";
        long version = (long)command.ExecuteScalar()!;
        return version is >= 0 and <= TRIGGER_SCHEMA ? version
            : throw new InvalidDataException("Unsupported task database version. Check the application version.");
    }

    private const int SNAPSHOT_SCHEMA = 1;
    private const int TRIGGER_SCHEMA = 2;
    private readonly string _root;
}
