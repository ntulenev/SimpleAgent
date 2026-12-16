using Microsoft.Data.Sqlite;

namespace SimpleAgent.Hosting;

/// <summary>Opens the shared local store and upgrades existing profiles without rewriting their notes.</summary>
internal static class MemoryDatabase
{
    internal static T Execute<T>(MemoryOptions settings, string profile, Func<SqliteCommand, T> operation)
    {
        Directory.CreateDirectory(settings.Root);
        var connection = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(settings.Root, DATABASE),
            Pooling = false
        };
        try
        {
            using var db = new SqliteConnection(connection.ConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                PRAGMA secure_delete=ON;
                CREATE TABLE IF NOT EXISTS notes(
                    id INTEGER PRIMARY KEY AUTOINCREMENT, profile TEXT NOT NULL, kind TEXT NOT NULL, body TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS profile_notes ON notes(profile,id);
                CREATE TABLE IF NOT EXISTS note_embeddings(
                    note_id INTEGER PRIMARY KEY, model TEXT NOT NULL, vector BLOB NOT NULL
                );
                CREATE TRIGGER IF NOT EXISTS invalidate_note_update AFTER UPDATE OF body ON notes
                BEGIN DELETE FROM note_embeddings WHERE note_id=OLD.id; END;
                CREATE TRIGGER IF NOT EXISTS invalidate_note_delete AFTER DELETE ON notes
                BEGIN DELETE FROM note_embeddings WHERE note_id=OLD.id; END;
                """;
            command.ExecuteNonQuery();
            command.Parameters.AddWithValue("$profile", profile);
            return operation(command);
        }
        catch (SqliteException error)
        {
            throw new IOException("Cannot access the local memory database.", error);
        }
    }

    private const string DATABASE = "notes-v1.sqlite";
}
