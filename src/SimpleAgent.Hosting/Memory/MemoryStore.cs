using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace SimpleAgent.Hosting;

/// <summary>Stores bounded local notes with parameterized SQLite queries and profile-scoped deletion.</summary>
internal sealed class MemoryStore : IMemoryWorkspace, ILocalRecall
{
    /// <summary>Captures the profile without opening the database until the first operation.</summary>
    /// <param name="options">Validated memory settings for the current host.</param>
    public MemoryStore(IOptions<MemoryOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
        ActiveProfile = _options.MemoryProfile;
    }

    internal MemoryStore(IOptions<MemoryOptions> options, ISemanticIndex index) : this(options)
    {
        ArgumentNullException.ThrowIfNull(index);
        _index = index;
    }

    /// <inheritdoc/>
    public string? ActiveProfile { get; private set; }

    /// <inheritdoc/>
    public bool SemanticEnabled => _index is not null;

    /// <inheritdoc/>
    public void SelectProfile(string? profile)
    {
        if (profile is not null && !MemoryOptions.IsProfileName(profile))
        {
            throw new ArgumentException("Choose a valid profile name.", nameof(profile));
        }
        ActiveProfile = profile;
    }

    /// <inheritdoc/>
    public bool Edit(long id, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (text.Length > MemoryOptions.MAX_TEXT_LENGTH)
        {
            throw new ArgumentException($"Supply at most {MemoryOptions.MAX_TEXT_LENGTH} characters.", nameof(text));
        }
        return Execute(command => Update(command, id, text));
    }

    private static bool Update(SqliteCommand command, long id, string text)
    {
        command.CommandText = "UPDATE notes SET body=$text WHERE profile=$profile AND id=$id";
        command.Parameters.AddWithValue("$text", text);
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() != 0;
    }

    /// <inheritdoc/>
    public long Add(string kind, string text) => Write(kind, text, null);

    /// <inheritdoc/>
    public long Accept(MemorySuggestion suggestion)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        if (ActiveProfile != suggestion.Profile || suggestion.Exchange < 1)
        {
            throw new InvalidOperationException("The suggestion is no longer available.");
        }
        return Write(suggestion.Kind, suggestion.Text, suggestion);
    }

    /// <inheritdoc/>
    public long Save(MemoryReview review, bool keepBoth)
    {
        ArgumentNullException.ThrowIfNull(review);
        if (review.Conflict is not null && !keepBoth || ActiveProfile != review.Profile)
        {
            throw new InvalidOperationException("Review the current profile before saving.");
        }
        return Write(review.Kind, review.Text, review.Proposal, review);
    }

    private long Write(string kind, string text, MemorySuggestion? suggestion, MemoryReview? review = null)
    {
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (!MemoryNote.Kinds.Contains(kind) || text.Length > MemoryOptions.MAX_TEXT_LENGTH)
        {
            throw new ArgumentException(
                $"Choose a valid category and supply at most {MemoryOptions.MAX_TEXT_LENGTH} characters.");
        }
        var profile = review?.Profile ?? suggestion?.Profile ?? ActiveProfile
            ?? throw new InvalidOperationException("Select a profile.");
        return MemoryDatabase.Execute(_options, profile, command =>
        {
            using var transaction = command.Connection!.BeginTransaction();
            command.Transaction = transaction;
            if (review is not null)
            {
                if (!review.Snapshot.SequenceEqual(ReadNotes(command)))
                {
                    throw new InvalidOperationException("Notes changed. Review again before saving.");
                }
                command.Parameters.RemoveAt("$capacity");
                if (review.Original is { } original)
                {
                    if (!Update(command, original.Id, text))
                    {
                        throw new InvalidOperationException("Note removed.");
                    }
                    transaction.Commit();
                    return original.Id;
                }
            }
            command.CommandText = """
                INSERT INTO notes(profile, kind, body)
                SELECT $profile, $kind, $body
                WHERE (SELECT COUNT(*) FROM notes WHERE profile=$profile) < $capacity
                RETURNING id
                """;
            command.Parameters.AddWithValue("$kind", kind);
            command.Parameters.AddWithValue("$body", text);
            command.Parameters.AddWithValue("$capacity", CAPACITY);
            if (command.ExecuteScalar() is not long id)
            {
                throw new InvalidOperationException("Memory profile is full. Forget an entry first.");
            }
            if (suggestion is not null)
            {
                command.CommandText = """
                    UPDATE note_sources SET origin=$source || ' · ' || datetime('now') || ' UTC' WHERE note_id=$id
                    """;
                command.Parameters.AddWithValue("$id", id);
                command.Parameters.AddWithValue("$source", suggestion.Source);
                command.ExecuteNonQuery();
            }
            transaction.Commit();
            return id;
        });
    }

    /// <inheritdoc/>
    public bool Forget(long id) => Execute(command =>
    {
        command.CommandText = "DELETE FROM notes WHERE profile=$profile AND id=$id";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() != 0;
    });

    /// <inheritdoc/>
    public IReadOnlyList<string> List(string? query) => Notes()
        .Where(note => query is null || note.Text.Contains(query, StringComparison.OrdinalIgnoreCase))
        .Select(note => $"{note.Id} [{note.Kind}] {note.Text}").ToArray();

    /// <inheritdoc/>
    public IReadOnlyList<string> Recall(string question)
    {
        ArgumentNullException.ThrowIfNull(question);
        if (ActiveProfile is null)
        {
            return [];
        }
        return ForPrompt(MemoryRanking.Rank(question, Notes()));
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<string>> RecallAsync(string question, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(question);
        return ForPrompt(await FindAsync(question, token));
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<MemoryNote>> FindAsync(string question, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(question);
        token.ThrowIfCancellationRequested();
        if (ActiveProfile is not { } profile)
        {
            return [];
        }
        var notes = MemoryDatabase.Execute(_options, profile, ReadNotes);
        token.ThrowIfCancellationRequested();
        if (profile != ActiveProfile || notes.Count == 0)
        {
            return [];
        }
        if (_index is null)
        {
            return MemoryRanking.Rank(question, notes);
        }
        var matches = await _index.SearchAsync(profile, notes, question, token);
        token.ThrowIfCancellationRequested();
        if (profile != ActiveProfile)
        {
            return [];
        }
        var current = MemoryDatabase.Execute(_options, profile, ReadNotes).ToHashSet();
        token.ThrowIfCancellationRequested();
        return profile == ActiveProfile ? MemoryRanking.Rank(question, notes.Where(current.Contains), matches) : [];
    }

    private static IReadOnlyList<string> ForPrompt(IEnumerable<MemoryNote> notes) =>
        notes.Select(note => $"[{note.Kind}] {note.Text}").ToArray();

    /// <inheritdoc/>
    public IReadOnlyList<MemoryNote> Notes() => Execute(ReadNotes);

    IReadOnlyList<string> ILocalRecall.Recall(string profile, string question)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(profile);
        if (!MemoryOptions.IsProfileName(profile))
        {
            throw new ArgumentException("Choose a valid profile name.", nameof(profile));
        }
        var notes = MemoryDatabase.Execute(_options, profile, ReadNotes);
        return ForPrompt(MemoryRanking.Rank(question, notes));
    }

    private static IReadOnlyList<MemoryNote> ReadNotes(SqliteCommand command)
    {
        command.CommandText = """
            SELECT id,kind,body,origin || coalesce(' · edited ' || edited || ' UTC', '')
            FROM notes LEFT JOIN note_sources ON notes.id=note_sources.note_id
            WHERE profile=$profile ORDER BY id DESC LIMIT $capacity
            """;
        command.Parameters.AddWithValue("$capacity", CAPACITY);
        using var rows = command.ExecuteReader();
        var result = new List<MemoryNote>();
        while (rows.Read())
        {
            var note = new MemoryNote(rows.GetInt64(0), rows.GetString(1), rows.GetString(BODY_COLUMN));
            result.Add(rows.IsDBNull(SOURCE_COLUMN) ? note : note with { Source = rows.GetString(SOURCE_COLUMN) });
        }
        return result;
    }

    private T Execute<T>(Func<SqliteCommand, T> operation) =>
        MemoryDatabase.Execute(_options,
            ActiveProfile ?? throw new InvalidOperationException("Select a memory profile."), operation);

    private const int SOURCE_COLUMN = 3;
    private const int BODY_COLUMN = 2;
    private const int CAPACITY = 1_000;
    private readonly MemoryOptions _options;
    private readonly ISemanticIndex? _index;
}
