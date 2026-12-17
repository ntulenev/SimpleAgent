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

    private readonly string _root;
}
