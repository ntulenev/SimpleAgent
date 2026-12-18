using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SealBot;

/// <summary>Persists only exchange positions. Summary text is rebuilt from the verified chat prefix.</summary>
internal static class SqliteChatContext
{
    internal static void Save(SqliteCommand command, Guid id, ChatSelection selection)
    {
        command.Parameters.Clear();
        command.CommandText = "SELECT COUNT(*) FROM turns WHERE chat=$id";
        command.Parameters.AddWithValue("$id", id);
        long count = (long)command.ExecuteScalar()!;
        if (selection.Through < 0 || selection.Through > count
            || selection.Pins.Any(number => number < 1 || number > selection.Through))
        {
            throw new InvalidDataException("Invalid context positions.");
        }
        command.CommandText = """
            INSERT INTO chat_context(chat,through_turn,pins) VALUES($id,$through,$pins)
            ON CONFLICT(chat) DO UPDATE SET through_turn=excluded.through_turn,pins=excluded.pins
            """;
        command.Parameters.AddWithValue("$through", selection.Through);
        command.Parameters.AddWithValue("$pins", JsonSerializer.Serialize(selection.Pins));
        command.ExecuteNonQuery();
    }

    internal static ChatSelection Read(SqliteCommand command, Guid id, int count)
    {
        command.Parameters.Clear();
        command.CommandText = "SELECT through_turn,pins FROM chat_context WHERE chat=$id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return ChatSelection.Empty;
        }
        if (reader.GetValue(0) is not long through || through is < 0 or > int.MaxValue
            || reader.GetValue(1) is not string json
            || JsonSerializer.Deserialize<ImmutableSortedSet<int>>(json) is not { } pins
            || pins.Any(number => number < 1 || number > through))
        {
            throw new InvalidDataException("Invalid context settings.");
        }
        return new ChatSelection((int)through, pins).Prefix(count);
    }

    internal const string SCHEMA = """
        CREATE TABLE IF NOT EXISTS chat_context(
            chat TEXT PRIMARY KEY REFERENCES chats(id) ON DELETE CASCADE,
            through_turn INTEGER NOT NULL,pins TEXT NOT NULL);
        PRAGMA user_version=3;
        """;
}
