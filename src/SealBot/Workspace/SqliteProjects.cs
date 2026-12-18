using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SealBot;

/// <summary>Reads memberships and commits local project edits against the history owner and revision.</summary>
internal static class SqliteProjects
{
    internal static ImmutableArray<ResearchProject> List(SqliteCommand command, string owner)
    {
        command.Parameters.AddWithValue("$owner", owner);
        command.CommandText = """
            SELECT p.id,p.name,p.revision,c.id,c.title,c.model,c.updated,c.pinned,c.archived,c.revision,d.content
            FROM projects p LEFT JOIN members m ON m.project=p.id
            LEFT JOIN chats c ON c.id=m.chat AND c.owner=p.owner
            LEFT JOIN project_details d ON d.project=p.id
            WHERE p.owner=$owner ORDER BY p.name COLLATE NOCASE,p.id,c.updated DESC,c.id
            """;
        using var rows = command.ExecuteReader();
        var result = ImmutableArray.CreateBuilder<ResearchProject>();
        while (rows.Read())
        {
            var id = new ProjectId(rows.GetGuid(0));
            if (result.Count == 0 || result[^1].Id != id)
            {
                var details = rows.IsDBNull(DETAILS) ? new ProjectDetails()
                    : JsonSerializer.Deserialize<ProjectDetails>(rows.GetString(DETAILS))
                        ?? throw new InvalidDataException("Invalid project details.");
                details.Validate();
                result.Add(new ResearchProject(id, rows.GetString(1), rows.GetInt64(REVISION)) { Details = details });
            }
            if (!rows.IsDBNull(CHAT))
            {
                var header = new ChatHeader(rows.GetGuid(CHAT), rows.GetString(TITLE), rows.GetString(MODEL),
                    new DateTimeOffset(rows.GetInt64(UPDATED), TimeSpan.Zero), rows.GetBoolean(PINNED),
                    rows.GetBoolean(ARCHIVED), rows.GetInt64(CHAT_REVISION));
                result[^1] = result[^1] with { Chats = result[^1].Chats.Add(header) };
            }
        }
        return result.ToImmutable();
    }

    internal static int Write(SqliteCommand command, string owner, ResearchProject project, bool delete)
    {
        project.Validate();
        using var transaction = command.Connection!.BeginTransaction();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$owner", owner);
        command.Parameters.AddWithValue("$project", project.Id.Value);
        command.Parameters.AddWithValue("$version", project.Revision);
        command.Parameters.AddWithValue("$name", project.Name.Trim());
        command.CommandText = "SELECT enabled FROM preferences WHERE id=1";
        if (!delete && command.ExecuteScalar() is 0L)
        {
            throw new InvalidOperationException("Enable local history before changing projects.");
        }
        command.CommandText = delete
            ? "DELETE FROM projects WHERE id=$project AND owner=$owner AND revision=$version"
            : project.Revision == 0
                ? "INSERT INTO projects(id,name,revision,owner) VALUES($project,$name,1,$owner)"
                : """
                  UPDATE projects SET name=$name,revision=revision+1
                  WHERE id=$project AND owner=$owner AND revision=$version
                  """;
        if (command.ExecuteNonQuery() != 1)
        {
            throw new InvalidOperationException("Project changed. Reopen the workspace.");
        }
        if (!delete)
        {
            command.CommandText = "INSERT OR REPLACE INTO project_details(project,content) VALUES($project,$data)";
            command.Parameters.AddWithValue("$data", JsonSerializer.Serialize(project.Details));
            command.ExecuteNonQuery();
            command.CommandText = "DELETE FROM members WHERE project=$project";
            command.ExecuteNonQuery();
            var chat = command.Parameters.Add("$chat", SqliteType.Text);
            var expected = command.Parameters.Add("$revision", SqliteType.Integer);
            command.CommandText = """
                INSERT INTO members(project,chat)
                SELECT $project,id FROM chats WHERE owner=$owner AND id=$chat AND revision=$revision
                """;
            foreach (var header in project.Chats)
            {
                chat.Value = header.Id;
                expected.Value = header.Revision;
                if (command.ExecuteNonQuery() != 1)
                {
                    throw new InvalidOperationException("Conversation changed. Reopen the workspace.");
                }
            }
        }
        transaction.Commit();
        return 1;
    }

    internal const string SCHEMA = """
        CREATE TABLE IF NOT EXISTS projects(id TEXT PRIMARY KEY,owner TEXT NOT NULL,name TEXT NOT NULL,
            revision INTEGER NOT NULL,UNIQUE(owner,name));
        CREATE TABLE IF NOT EXISTS members(project TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
            chat TEXT NOT NULL REFERENCES chats(id) ON DELETE CASCADE,PRIMARY KEY(project,chat));
        CREATE TABLE IF NOT EXISTS project_details(project TEXT PRIMARY KEY REFERENCES projects(id) ON DELETE CASCADE,
            content TEXT NOT NULL);
        PRAGMA user_version=6;
        """;
    private const int REVISION = 2;
    private const int CHAT = 3;
    private const int TITLE = 4;
    private const int MODEL = 5;
    private const int UPDATED = 6;
    private const int PINNED = 7;
    private const int ARCHIVED = 8;
    private const int CHAT_REVISION = 9;
    private const int DETAILS = 10;
}
