using Microsoft.Data.Sqlite;

namespace SealBot;

/// <summary>A prefix to clone atomically with the first successful follow-up in a branch.</summary>
/// <param name="Source">Chat revision that supplied the displayed context.</param>
/// <param name="Count">Number of completed exchanges to preserve.</param>
internal sealed record ChatOrigin(ChatHeader Source, int Count)
{
    internal void CopyTo(SqliteCommand command, Guid destination, string owner)
    {
        command.Parameters.Clear();
        command.CommandText = """
            SELECT turns.id FROM turns JOIN chats ON chats.id=turns.chat
            WHERE chats.id=$source AND owner=$owner AND revision=$revision ORDER BY turns.id LIMIT $count
            """;
        command.Parameters.AddWithValue("$source", Source.Id);
        command.Parameters.AddWithValue("$owner", owner);
        command.Parameters.AddWithValue("$revision", Source.Revision);
        // Editing the first question copies no turns but must still verify the source revision.
        int required = Math.Max(1, Count);
        command.Parameters.AddWithValue("$count", required);
        using var reader = command.ExecuteReader();
        var ids = new List<long>();
        while (reader.Read())
        {
            ids.Add(reader.GetInt64(0));
        }
        reader.Close();
        if (Count < 0 || ids.Count != required)
        {
            throw new InvalidOperationException("Reopen the original conversation before branching.");
        }
        foreach (long id in ids.Take(Count))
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
                INSERT INTO inputs(turn,settings) SELECT $copy,settings FROM inputs WHERE turn=$id;
                INSERT INTO links(turn,owner,digest)
                SELECT $copy,owner,digest FROM links WHERE turn=$id AND owner=$owner ORDER BY id;
                """;
            command.ExecuteNonQuery();
        }
    }
}
