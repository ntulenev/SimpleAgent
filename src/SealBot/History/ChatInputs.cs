using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SealBot;

/// <summary>Persists input snapshots in the same transaction as the completed exchange.</summary>
internal static class ChatInputs
{
    internal static void Save(SqliteCommand command, string owner, ChatExchange turn)
    {
        if (turn.Settings is not { } settings)
        {
            return;
        }
        if (!settings.Names.SequenceEqual(turn.Files.Select(file => file.Name))
            || turn.Files.Sum(file => (long)file.Length) > ChatFile.MAX_BYTES)
        {
            throw new InvalidDataException("Inconsistent attachment set.");
        }
        command.Parameters.Clear();
        command.CommandText = "INSERT INTO inputs(turn,settings) VALUES(last_insert_rowid(),$settings) RETURNING turn";
        command.Parameters.AddWithValue("$settings", JsonSerializer.Serialize(settings));
        long id = (long)command.ExecuteScalar()!;
        foreach (var file in turn.Files)
        {
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$owner", owner);
            command.Parameters.AddWithValue("$digest", file.Digest);
            command.Parameters.AddWithValue("$data", file.CopyBytes());
            command.CommandText = """
                SELECT 1 FROM blobs WHERE owner=$owner AND digest=$digest AND data=$data
                """;
            if (command.ExecuteScalar() is null)
            {
                command.CommandText = """
                    SELECT coalesce(sum(length(data)),0) FROM blobs WHERE owner=$owner AND digest<>$digest
                    """;
                if ((long)command.ExecuteScalar()! + file.Length > STORAGE_LIMIT)
                {
                    throw new IOException("Attachment storage is full.");
                }
                command.CommandText = """
                    INSERT INTO blobs(owner,digest,data) VALUES($owner,$digest,$data)
                    ON CONFLICT(owner,digest) DO UPDATE SET data=excluded.data
                    """;
                command.ExecuteNonQuery();
            }
            command.CommandText = "INSERT INTO links(turn,owner,digest) VALUES($turn,$owner,$digest)";
            command.Parameters.AddWithValue("$turn", id);
            command.ExecuteNonQuery();
        }
    }

    internal static ChatSettings? ReadSettings(object value)
    {
        if (value is not string json)
        {
            return null;
        }
        try
        {
            var settings = JsonSerializer.Deserialize<ChatSettings>(json);
            return settings is not null && !settings.Names.IsDefault && Enum.IsDefined(settings.Mode)
                && settings.Names.All(name => !string.IsNullOrWhiteSpace(name)) ? settings : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static ImmutableArray<ChatFile> Read(SqliteCommand command, string owner, long turn, ChatSettings settings)
    {
        command.Parameters.Clear();
        command.CommandText = """
            SELECT digest,length(data),typeof(data) AS storage,data FROM links JOIN blobs USING(owner,digest)
            WHERE turn=$turn AND owner=$owner ORDER BY links.id
            """;
        command.Parameters.AddWithValue("$turn", turn);
        command.Parameters.AddWithValue("$owner", owner);
        using var reader = command.ExecuteReader();
        var result = ImmutableArray.CreateBuilder<ChatFile>();
        int available = ChatFile.MAX_BYTES;
        while (reader.Read())
        {
            if (result.Count >= settings.Names.Length || reader["storage"] is not BLOB_TYPE
                || reader.GetInt64(1) > available)
            {
                throw new InvalidDataException("Invalid attachment set.");
            }
            var file = new ChatFile(settings.Names[result.Count], (byte[])reader["data"]);
            if (reader["digest"] is not string digest || file.Digest != digest)
            {
                throw new InvalidDataException("Damaged attachment.");
            }
            available -= file.Length;
            result.Add(file);
        }
        if (result.Count != settings.Names.Length)
        {
            throw new InvalidDataException("Missing attachment.");
        }
        return result.ToImmutable();
    }

    private const string BLOB_TYPE = "blob";
    private const long STORAGE_LIMIT = 512L * 1024 * 1024;
    internal const string SCHEMA = """
        CREATE TABLE IF NOT EXISTS inputs(turn INTEGER PRIMARY KEY REFERENCES turns(id) ON DELETE CASCADE,
            settings TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS blobs(owner TEXT NOT NULL,digest TEXT NOT NULL,data BLOB NOT NULL,
            PRIMARY KEY(owner,digest));
        CREATE TABLE IF NOT EXISTS links(id INTEGER PRIMARY KEY,turn INTEGER NOT NULL
            REFERENCES inputs(turn) ON DELETE CASCADE,owner TEXT NOT NULL,digest TEXT NOT NULL,
            FOREIGN KEY(owner,digest) REFERENCES blobs(owner,digest));
        CREATE INDEX IF NOT EXISTS by_turn ON links(turn);
        CREATE INDEX IF NOT EXISTS by_blob ON links(owner,digest);
        CREATE TRIGGER IF NOT EXISTS prune AFTER DELETE ON links BEGIN
            DELETE FROM blobs WHERE owner=old.owner AND digest=old.digest AND NOT EXISTS
                (SELECT 1 FROM links WHERE owner=old.owner AND digest=old.digest);
        END;
        PRAGMA user_version=2;
        """;
}
