using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Stores local SealBot conversations independently of named CLI checkpoints.</summary>
internal sealed class ChatArchive : IChatArchive, IWorkspaceStore
{
    internal static IChatArchive Open(string directory) => new ChatArchive(directory);

    private ChatArchive(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
        _connection = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "history-v1.sqlite"),
            ForeignKeys = true,
            Pooling = false,
            DefaultTimeout = LOCK_SECONDS
        }.ConnectionString;
    }

    /// <inheritdoc/>
    public ImmutableArray<ResearchProject> Projects(ProviderIdentity owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return Execute(command => SqliteProjects.List(command, Scope(owner)));
    }

    /// <inheritdoc/>
    public void SaveProject(ProviderIdentity owner, ResearchProject project)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(project);
        Execute(command => SqliteProjects.Write(command, Scope(owner), project, false));
    }

    /// <inheritdoc/>
    public ResearchSnapshot Capture(ProviderIdentity owner, ResearchProject project)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(project);
        var current = Verify();
        var chats = current.Chats.Select(chat => ReadCore(owner, chat, null, false, skipFiles: true))
            .ToImmutableArray();
        Verify();
        return new ResearchSnapshot(current, chats);

        ResearchProject Verify()
        {
            var stored = Projects(owner).SingleOrDefault(item => item.Id == project.Id);
            if (stored is null || stored.Revision != project.Revision || !stored.Chats.SequenceEqual(project.Chats))
            {
                throw new InvalidOperationException("The project or its sources changed. Reopen the workspace.");
            }
            return stored;
        }
    }

    /// <inheritdoc/>
    public void ExportProject(ProviderIdentity owner, ResearchProject project, string path)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var snapshot = Capture(owner, project);
        if (snapshot.Unavailable != 0)
        {
            throw new InvalidDataException("A saved snapshot is damaged. Review the evidence before export.");
        }
        AgentHost.WriteResearchReport(path, WorkspaceReport.Compose(snapshot));
    }

    /// <inheritdoc/>
    public void DeleteProject(ProviderIdentity owner, ResearchProject project)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(project);
        Execute(command => SqliteProjects.Write(command, Scope(owner), project, true));
    }

    /// <inheritdoc/>
    public bool Enabled
    {
        get => Execute(command =>
        {
            command.CommandText = "SELECT enabled FROM preferences WHERE id=1";
            return command.ExecuteScalar() is not 0L;
        });
        set => Execute(command =>
        {
            command.CommandText = "INSERT OR REPLACE INTO preferences(id,enabled) VALUES(1,$enabled)";
            command.Parameters.AddWithValue("$enabled", value);
            return command.ExecuteNonQuery();
        });
    }

    /// <inheritdoc/>
    public ImmutableArray<ChatHeader> List(ProviderIdentity owner, bool archived, string query)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(query);
        return Execute(command =>
        {
            command.CommandText = """
                SELECT id,title,model,updated,pinned,archived,revision FROM chats
                WHERE owner=$owner AND archived=$archived
                """;
            command.Parameters.AddWithValue("$owner", Scope(owner));
            command.Parameters.AddWithValue("$archived", archived);
            if (!string.IsNullOrWhiteSpace(query))
            {
                command.CommandText += """

                    AND (instr(folded,$title)>0 OR id IN
                        (SELECT chat FROM turns WHERE rowid IN (SELECT rowid FROM words WHERE words MATCH $terms)))
                    """;
                command.Parameters.AddWithValue("$title", query.Trim().ToUpperInvariant());
                var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                    .Select(term => "\"" + term.Replace("\"", "\"\"") + "\"*");
                command.Parameters.AddWithValue("$terms", string.Join(" AND ", terms));
            }
            command.CommandText += " ORDER BY pinned DESC,updated DESC,id";
            using var reader = command.ExecuteReader();
            var items = ImmutableArray.CreateBuilder<ChatHeader>();
            while (reader.Read())
            {
                items.Add(new ChatHeader(Guid.Parse((string)reader["id"]), (string)reader["title"],
                    (string)reader["model"], new DateTimeOffset((long)reader["updated"], TimeSpan.Zero),
                    (long)reader["pinned"] != 0, (long)reader["archived"] != 0, (long)reader["revision"]));
            }
            return items.ToImmutable();
        });
    }

    /// <inheritdoc/>
    public SavedChat Read(ProviderIdentity owner, ChatHeader chat, int? through = null) =>
        ReadCore(owner, chat, through, textOnly: false);

    private SavedChat ReadCore(ProviderIdentity owner, ChatHeader chat, int? through, bool textOnly,
        bool skipFiles = false)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(chat);
        return Execute(command =>
        {
            using var transaction = command.Connection!.BeginTransaction(deferred: true);
            command.Parameters.AddWithValue("$limit", through ?? int.MaxValue);
            command.Transaction = transaction;
            Match(command, owner, chat);
            command.CommandText = """
                SELECT turns.id,question,answer,sources,turns.model,inputs.turn AS inputId,settings,payload,checksum
                FROM turns JOIN chats ON chats.id=turns.chat
                LEFT JOIN inputs ON inputs.turn=turns.id
                LEFT JOIN evidence ON evidence.turn=turns.id
                WHERE chats.id=$id AND owner=$owner AND revision=$revision ORDER BY turns.rowid LIMIT $limit
                """;
            using var reader = command.ExecuteReader();
            var turns = ImmutableArray.CreateBuilder<ChatExchange>();
            long last = 0;
            bool unavailable = false;
            while (reader.Read())
            {
                last = (long)reader["id"];
                bool hasInputs = !textOnly && reader["inputId"] is not DBNull;
                var settings = hasInputs ? ChatInputs.ReadSettings(reader["settings"]) : null;
                unavailable = hasInputs && settings is null;
                var sources = JsonSerializer.Deserialize<string[]>((string)reader["sources"])
                    ?? throw new InvalidDataException("Unreadable citations.");
                var evidence = textOnly ? null : ChatEvidence.Read(reader["payload"], reader["checksum"]);
                turns.Add(new ChatExchange((string)reader["question"], (string)reader["answer"],
                    [.. sources], (string)reader["model"])
                {
                    Settings = settings,
                    Evidence = evidence,
                    EvidenceUnavailable = !textOnly && reader["payload"] is not DBNull && evidence is null
                });
            }
            reader.Close();
            EnsureCurrent(turns.Count);
            if (through is not null && turns.Count != through)
            {
                throw new InvalidOperationException("The selected exchange is unavailable.");
            }
            if (!skipFiles && turns[^1].Settings is { } active)
            {
                try
                {
                    turns[^1] = turns[^1] with { Files = ChatInputs.Read(command, Scope(owner), last, active) };
                }
                catch (InvalidDataException)
                {
                    // A partial or unverified selection must never enter a new request.
                    unavailable = true;
                }
            }
            var saved = new SavedChat(chat, turns.ToImmutable()) { FilesUnavailable = unavailable };
            if (!textOnly)
            {
                try
                {
                    var selection = SqliteChatContext.Read(command, chat.Id, turns.Count);
                    if (!selection.Pins.IsEmpty)
                    {
                        ChatReplay.Pinned(saved.Turns, selection.Pins);
                    }
                    saved = saved with { Selection = selection };
                }
                catch (Exception error) when (error is JsonException or InvalidDataException
                    or InvalidOperationException)
                {
                    saved = saved with { ContextUnavailable = true };
                }
            }
            transaction.Commit();
            return saved;
        });
    }

    /// <inheritdoc/>
    public ChatHeader Append(ProviderIdentity owner, ChatHeader? current, ChatExchange turn,
        ChatOrigin? origin = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(turn);
        if (origin is not null && current is not null)
        {
            throw new ArgumentException("Only a new chat can inherit messages.", nameof(origin));
        }
        string title = origin is null ? current?.Title ?? Title(turn.Question) : Title("Branch · " + turn.Question);
        return Save(owner, current, title, [turn], origin);
    }

    /// <inheritdoc/>
    public ChatHeader Copy(ProviderIdentity from, ProviderIdentity to, ChatHeader chat)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(chat);
        var saved = ReadCore(from, chat, null, textOnly: true);
        return Save(to, null, chat.Title, saved.Turns);
    }

    private ChatHeader Save(ProviderIdentity owner, ChatHeader? current, string title,
        ImmutableArray<ChatExchange> turns, ChatOrigin? origin = null) => Execute(command =>
    {
        var header = current ?? new ChatHeader(Guid.NewGuid(), title, owner.Model, default, false, false, 0);
        using var transaction = command.Connection!.BeginTransaction();
        command.Transaction = transaction;
        command.CommandText = "SELECT enabled FROM preferences WHERE id=1";
        if (command.ExecuteScalar() is 0L)
        {
            throw new InvalidOperationException("Saving is disabled.");
        }
        var now = DateTimeOffset.UtcNow;
        Match(command, owner, header);
        command.Parameters.AddWithValue("$model", turns[^1].Model);
        command.Parameters.AddWithValue("$updated", now.UtcTicks);
        if (current is null)
        {
            command.CommandText = """
                INSERT INTO chats(id,owner,title,folded,model,updated)
                VALUES($id,$owner,$title,$folded,$model,$updated)
                """;
            SetTitle(command, title);
        }
        else
        {
            command.CommandText = """
                UPDATE chats SET updated=$updated,model=$model,archived=0,revision=revision+1
                WHERE id=$id AND owner=$owner AND revision=$revision
                """;
        }
        EnsureCurrent(command.ExecuteNonQuery());
        if (origin is not null)
        {
            SqliteChatBranch.Copy(command, origin, header.Id, Scope(owner));
        }
        const string insert = """
            INSERT INTO turns(chat,question,answer,sources,model) VALUES($id,$question,$answer,$sources,$model)
            RETURNING id
            """;
        foreach (var turn in turns)
        {
            command.Parameters.Clear();
            command.CommandText = insert;
            command.Parameters.AddWithValue("$id", header.Id);
            command.Parameters.AddWithValue("$question", turn.Question);
            command.Parameters.AddWithValue("$answer", turn.Answer);
            command.Parameters.AddWithValue("$sources", JsonSerializer.Serialize(turn.Sources));
            command.Parameters.AddWithValue("$model", turn.Model);
            long id = (long)command.ExecuteScalar()!;
            ChatInputs.Save(command, Scope(owner), turn);
            if (turn.Evidence is { } evidence)
            {
                ChatEvidence.Save(command, id, evidence);
            }
        }
        if (turns[^1].Selection is { } selection)
        {
            SqliteChatContext.Save(command, header.Id, selection);
        }
        transaction.Commit();
        return header with { Updated = now, Model = turns[^1].Model, Revision = header.Revision + 1, Archived = false };
    });

    /// <inheritdoc/>
    public ChatHeader SelectContext(ProviderIdentity owner, ChatHeader chat, ChatSelection selection)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(chat);
        ArgumentNullException.ThrowIfNull(selection);
        return Execute(command =>
        {
            using var transaction = command.Connection!.BeginTransaction();
            command.Transaction = transaction;
            Match(command, owner, chat);
            command.CommandText = """
                UPDATE chats SET revision=revision+1 WHERE id=$id AND owner=$owner AND revision=$revision
                    AND (SELECT enabled FROM preferences WHERE id=1) IS NOT 0
                """;
            EnsureCurrent(command.ExecuteNonQuery());
            SqliteChatContext.Save(command, chat.Id, selection);
            transaction.Commit();
            return chat with { Revision = chat.Revision + 1 };
        });
    }

    /// <inheritdoc/>
    public ChatHeader Edit(ProviderIdentity owner, ChatHeader chat, string title, bool pinned, bool archived)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(chat);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        return Execute(command =>
        {
            Match(command, owner, chat);
            command.CommandText = """
                UPDATE chats SET title=$title,folded=$folded,pinned=$pinned,archived=$archived,revision=revision+1
                WHERE id=$id AND owner=$owner AND revision=$revision
                """;
            SetTitle(command, title.Trim());
            command.Parameters.AddWithValue("$pinned", pinned);
            command.Parameters.AddWithValue("$archived", archived);
            EnsureCurrent(command.ExecuteNonQuery());
            return chat with
            {
                Title = title.Trim(),
                Pinned = pinned,
                Archived = archived,
                Revision = chat.Revision + 1
            };
        });
    }

    /// <inheritdoc/>
    public void ForgetFiles(ProviderIdentity owner, ChatHeader chat)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(chat);
        Execute(command =>
        {
            using var transaction = command.Connection!.BeginTransaction();
            command.Transaction = transaction;
            Match(command, owner, chat);
            command.CommandText = """
                UPDATE chats SET revision=revision+1 WHERE id=$id AND owner=$owner AND revision=$revision
                """;
            EnsureCurrent(command.ExecuteNonQuery());
            command.CommandText = """
                DELETE FROM links WHERE owner=$owner AND turn IN (SELECT id FROM turns WHERE chat=$id);
                DELETE FROM inputs WHERE turn IN (SELECT id FROM turns WHERE chat=$id)
                    AND CASE WHEN typeof(settings)<>'text' OR NOT json_valid(settings) THEN 1
                             ELSE json_type(settings)<>'object' END;
                UPDATE inputs SET settings=json_set(settings,'$.Names',json_array())
                WHERE turn IN (SELECT id FROM turns WHERE chat=$id);
                """;
            int count = command.ExecuteNonQuery();
            transaction.Commit();
            return count;
        });
    }

    /// <inheritdoc/>
    public void Delete(ProviderIdentity owner, ChatHeader chat)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(chat);
        Execute(command =>
        {
            Match(command, owner, chat);
            command.CommandText = "DELETE FROM chats WHERE id=$id AND owner=$owner AND revision=$revision";
            int count = command.ExecuteNonQuery();
            EnsureCurrent(count);
            return count;
        });
    }

    /// <inheritdoc/>
    public void Export(ProviderIdentity owner, ChatHeader chat, string path)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(chat);
        ArgumentNullException.ThrowIfNull(path);
        string markdown = ReadCore(owner, chat, null, textOnly: true).Markdown();
        if (!string.Equals(Path.GetExtension(path), ".md", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Choose a Markdown file.");
        }
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetRandomFileName());
        using var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(markdown);
            }
            File.Move(temporary, path);
        }
        finally
        {
            stream.Dispose();
            File.Delete(temporary);
        }
    }

    private static void EnsureCurrent(int count)
    {
        if (count == 0)
        {
            throw new InvalidOperationException("Chat changed. Reopen it from history.");
        }
    }

    private static string Title(string question)
    {
        string first = question.Trim().ReplaceLineEndings(" ");
        return first.Length > TITLE_LENGTH ? first[..TITLE_LENGTH] + "…" : first;
    }

    private static void SetTitle(SqliteCommand command, string title)
    {
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$folded", title.ToUpperInvariant());
    }

    private static void Match(SqliteCommand command, ProviderIdentity owner, ChatHeader chat)
    {
        command.Parameters.AddWithValue("$owner", Scope(owner));
        command.Parameters.AddWithValue("$id", chat.Id);
        command.Parameters.AddWithValue("$revision", chat.Revision);
    }

    private static string Scope(ProviderIdentity owner)
    {
        if (owner.Provider == ProviderIdentity.CODEX && string.IsNullOrWhiteSpace(owner.AccountId))
        {
            throw new InvalidOperationException("Sign in to access ChatGPT history.");
        }
        // Model changes within the same account are recorded per exchange.
        var value = JsonSerializer.SerializeToUtf8Bytes(new { owner.Provider, owner.AccountId });
        return Convert.ToHexString(SHA256.HashData(value));
    }

    private T Execute<T>(Func<SqliteCommand, T> action)
    {
        try
        {
            return WithDatabase(action);
        }
        catch (Exception error) when (error is SqliteException or JsonException or InvalidCastException
            or FormatException)
        {
            throw new IOException("Unable to read or update local chat history.", error);
        }
    }

    private T WithDatabase<T>(Func<SqliteCommand, T> action)
    {
        Directory.CreateDirectory(_directory);
        using var database = new SqliteConnection(_connection);
        database.Open();
        using var command = database.CreateCommand();
        command.CommandText = "PRAGMA user_version";
        long version = (long)command.ExecuteScalar()!;
        if (version is >= 0 and < SCHEMA_VERSION)
        {
            using var transaction = database.BeginTransaction();
            command.Transaction = transaction;
            command.CommandText = string.Join(Environment.NewLine, SCHEMA, ChatInputs.SCHEMA,
                SqliteChatContext.SCHEMA, ChatEvidence.SCHEMA, SqliteProjects.SCHEMA);
            command.ExecuteNonQuery();
            transaction.Commit();
            command.Transaction = null;
        }
        else if (version != SCHEMA_VERSION)
        {
            throw new InvalidDataException("Unsupported chat history version.");
        }
        return action(command);
    }

    private const int TITLE_LENGTH = 72;
    private const int LOCK_SECONDS = 3;
    private const int SCHEMA_VERSION = 6;
    private const string SCHEMA = """
        CREATE TABLE IF NOT EXISTS preferences(id INTEGER PRIMARY KEY,enabled INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS chats(id TEXT PRIMARY KEY,owner TEXT NOT NULL,title TEXT NOT NULL,
            folded TEXT NOT NULL,model TEXT NOT NULL,updated INTEGER NOT NULL,pinned INTEGER NOT NULL DEFAULT 0,
            archived INTEGER NOT NULL DEFAULT 0,revision INTEGER NOT NULL DEFAULT 1);
        CREATE INDEX IF NOT EXISTS recent ON chats(owner,archived,pinned DESC,updated DESC);
        CREATE TABLE IF NOT EXISTS turns(id INTEGER PRIMARY KEY,
            chat TEXT NOT NULL REFERENCES chats(id) ON DELETE CASCADE,
            question TEXT NOT NULL,answer TEXT NOT NULL,sources TEXT NOT NULL,model TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS history ON turns(chat);
        CREATE VIRTUAL TABLE IF NOT EXISTS words USING fts5(question,answer,content='turns',content_rowid='id');
        CREATE TRIGGER IF NOT EXISTS added AFTER INSERT ON turns BEGIN
            INSERT INTO words(rowid,question,answer) VALUES(new.id,new.question,new.answer);
        END;
        CREATE TRIGGER IF NOT EXISTS removed AFTER DELETE ON turns BEGIN
            INSERT INTO words(words,rowid,question,answer) VALUES('delete',old.id,old.question,old.answer);
        END;
        """;
    private readonly string _directory;
    private readonly string _connection;
}
