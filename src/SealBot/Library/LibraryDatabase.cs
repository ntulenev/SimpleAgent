using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using SimpleAgent.Models.Documents;

namespace SealBot;

/// <summary>Persists a versioned, rebuildable SQLite index scoped to one approved library.</summary>
internal static class LibraryDatabase
{
    internal static SqliteConnection Open(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
            ForeignKeys = true
        }.ConnectionString);
        try
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                PRAGMA secure_delete=ON;
                CREATE TABLE IF NOT EXISTS files(
                    path TEXT PRIMARY KEY, digest TEXT NOT NULL, label TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS chunks(
                    id INTEGER PRIMARY KEY AUTOINCREMENT, path TEXT REFERENCES files(path) ON DELETE CASCADE,
                    location TEXT NOT NULL, body TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS chunk_file ON chunks(path);
                CREATE TABLE IF NOT EXISTS vectors(
                    chunk INTEGER PRIMARY KEY REFERENCES chunks(id) ON DELETE CASCADE,
                    model TEXT NOT NULL, data BLOB NOT NULL
                );
                CREATE VIRTUAL TABLE IF NOT EXISTS passages USING fts5(body);
                CREATE TRIGGER IF NOT EXISTS add_passage AFTER INSERT ON chunks
                BEGIN INSERT INTO passages(rowid,body) VALUES(NEW.id,NEW.body); END;
                CREATE TRIGGER IF NOT EXISTS drop_passage AFTER DELETE ON chunks
                BEGIN DELETE FROM passages WHERE rowid=OLD.id; END;
                """;
            command.ExecuteNonQuery();
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    internal static List<IndexedPassage> Search(SqliteConnection db, string question, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var terms = Terms(question);
        if (terms.Length == 0)
        {
            return [];
        }
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT c.id,c.path,f.digest,f.label,c.location,c.body FROM passages
            JOIN chunks c ON c.id=passages.rowid JOIN files f ON f.path=c.path
            WHERE passages MATCH $query ORDER BY rank,c.id LIMIT $limit
            """;
        command.Parameters.AddWithValue("$query", string.Join(" OR ", terms.Select(word => $"\"{word}\"")));
        command.Parameters.AddWithValue("$limit", CANDIDATES);
        using var rows = command.ExecuteReader();
        var matches = new List<IndexedPassage>();
        while (rows.Read())
        {
            token.ThrowIfCancellationRequested();
            matches.Add(Read(rows));
        }
        return matches;
    }

    internal static List<IndexedPassage> Follow(SqliteConnection db, string query, string origin,
        CancellationToken token)
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT c.id,c.path,f.digest,f.label,c.location,c.body FROM chunks c JOIN files f ON f.path=c.path
            WHERE c.path<>$origin AND (f.label=$phrase COLLATE NOCASE
                OR c.id IN (SELECT rowid FROM passages WHERE passages MATCH $terms))
            ORDER BY (f.label=$phrase COLLATE NOCASE) DESC,c.id LIMIT $limit
            """;
        command.Parameters.AddWithValue("$origin", origin);
        command.Parameters.AddWithValue("$phrase", query);
        const string quote = "\"";
        command.Parameters.AddWithValue("$terms", quote + query.Replace(quote, quote + quote) + quote);
        command.Parameters.AddWithValue("$limit", CANDIDATES);
        using var rows = command.ExecuteReader();
        var matches = new List<IndexedPassage>();
        while (rows.Read())
        {
            token.ThrowIfCancellationRequested();
            matches.Add(Read(rows));
        }
        return matches;
    }

    internal static IndexedPassage Read(SqliteDataReader row) =>
        new(row.GetInt64(0), row.GetString(1), row.GetString(DIGEST), new KnowledgePassage(
            row.GetString(LABEL), row.GetString(LOCATION), row.GetString(BODY)));

    internal static string[] Terms(string question) => _words.Matches(question).Select(match => match.Value)
        .Distinct(StringComparer.OrdinalIgnoreCase).Take(MAX_TERMS).ToArray();

    internal const int CANDIDATES = 48;
    private const int MAX_TERMS = 32;
    private const int DIGEST = 2;
    private const int LABEL = 3;
    private const int LOCATION = 4;
    private const int BODY = 5;
    private static readonly Regex _words = new(@"[\p{L}\p{N}]{2,64}", RegexOptions.NonBacktracking);
}
