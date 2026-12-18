using Microsoft.Data.Sqlite;

namespace SealBot;

/// <summary>Copies the verified source prefix into the current SQLite transaction.</summary>
internal static class SqliteChatBranch
{
    internal static void Copy(SqliteCommand command, ChatOrigin origin, Guid destination, string owner)
    {
        command.Parameters.Clear();
        command.CommandText = """
            SELECT turns.id FROM turns JOIN chats ON chats.id=turns.chat
            WHERE chats.id=$source AND owner=$owner AND revision=$revision ORDER BY turns.id LIMIT $count
            """;
        command.Parameters.AddWithValue("$source", origin.Source.Id);
        command.Parameters.AddWithValue("$owner", owner);
        command.Parameters.AddWithValue("$revision", origin.Source.Revision);
        // Editing the first question copies no turns but must still verify the source revision.
        int required = Math.Max(1, origin.Count);
        command.Parameters.AddWithValue("$count", required);
        using var reader = command.ExecuteReader();
        var ids = new List<long>();
        while (reader.Read())
        {
            ids.Add(reader.GetInt64(0));
        }
        reader.Close();
        if (origin.Count < 0 || ids.Count != required)
        {
            throw new InvalidOperationException("Reopen the original conversation before branching.");
        }
        foreach (long id in ids.Take(origin.Count))
        {
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$destination", destination);
            command.CommandText = """
                INSERT INTO turns(chat,question,answer,sources,model)
                SELECT $destination,question,answer,sources,model FROM turns WHERE id=$id RETURNING id
                """;
            long copy = (long)command.ExecuteScalar()!;
            command.Parameters.AddWithValue("$copy", copy);
            command.Parameters.AddWithValue("$owner", owner);
            command.CommandText = """
                INSERT INTO evidence(turn,payload,checksum) SELECT $copy,payload,checksum FROM evidence WHERE turn=$id;
                INSERT INTO inputs(turn,settings) SELECT $copy,settings FROM inputs WHERE turn=$id;
                INSERT INTO links(turn,owner,digest)
                SELECT $copy,owner,digest FROM links WHERE turn=$id AND owner=$owner ORDER BY id;
                """;
            command.ExecuteNonQuery();
        }
    }
}
