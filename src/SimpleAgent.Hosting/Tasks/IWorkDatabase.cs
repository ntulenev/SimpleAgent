using Microsoft.Data.Sqlite;

namespace SimpleAgent.Hosting;

/// <summary>Opens the task database and ensures the shared schema exists.</summary>
internal interface IWorkDatabase
{
    /// <summary>Runs a synchronous operation on a dedicated SQLite connection.</summary>
    /// <param name="operation">Operation responsible for any transaction it requires.</param>
    T Execute<T>(Func<SqliteCommand, T> operation);
}
