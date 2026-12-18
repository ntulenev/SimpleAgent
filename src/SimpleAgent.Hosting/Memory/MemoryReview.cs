using System.Collections.Immutable;

namespace SimpleAgent.Hosting;

/// <summary>Compares a proposed change with one snapshot of the active profile.</summary>
public sealed class MemoryReview
{
    /// <summary>Checks exact duplicates, keyed facts and common first-person statements.</summary>
    /// <param name="store">Selected workspace.</param>
    /// <param name="kind">Final category.</param>
    /// <param name="text">Final text.</param>
    /// <param name="original">Note being edited, if any.</param>
    /// <param name="proposal">Optional conversation reference.</param>
    public MemoryReview(IMemoryWorkspace store, string kind, string text, MemoryNote? original = null,
        MemorySuggestion? proposal = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        Profile = store.ActiveProfile ?? throw new InvalidOperationException("Select a profile.");
        if (proposal is not null && (proposal.Profile != Profile || original is not null || proposal.Exchange < 1))
        {
            throw new InvalidOperationException("The proposal is no longer available.");
        }
        Kind = original?.Kind ?? kind;
        Text = text;
        Original = original;
        Proposal = proposal is null ? null : proposal with { Kind = Kind, Text = Text };
        Snapshot = [.. store.Notes()];
        if (original is not null && !Snapshot.Contains(original))
        {
            throw new InvalidOperationException("The note changed. Reopen memory to review it.");
        }
        var key = Key(text);
        foreach (var note in Snapshot)
        {
            if (note.Id == original?.Id)
            {
                continue;
            }
            if (Normalize(note.Text).Equals(Normalize(text), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Already saved as note {note.Id}.");
            }
            if (key is not null && key.Equals(Key(note.Text), StringComparison.OrdinalIgnoreCase))
            {
                Conflict ??= note;
                ConflictCount++;
            }
        }
    }

    private static string Normalize(string text) => text.Trim().TrimEnd(PERIOD).TrimEnd();

    private static string? Key(string text)
    {
        var normalized = Normalize(text);
        int separator = normalized.IndexOfAny(_separators);
        if (separator > 0 && separator < normalized.Length - 1)
        {
            return normalized[..separator].Trim();
        }
        foreach (var (subject, prefixes) in _subjects)
        {
            if (prefixes.Any(prefix => normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            {
                return subject;
            }
        }
        return null;
    }

    /// <summary>Gets the newest potentially inconsistent note.</summary>
    public MemoryNote? Conflict { get; }

    /// <summary>Gets the total number of possible conflicts.</summary>
    public int ConflictCount { get; }

    internal ImmutableArray<MemoryNote> Snapshot { get; }
    internal string Profile { get; }
    internal string Kind { get; }
    internal string Text { get; }
    internal MemoryNote? Original { get; }
    internal MemorySuggestion? Proposal { get; }

    private const char PERIOD = '.';
    private static readonly char[] _separators = [':', '='];
    private static readonly (string Subject, string[] Prefixes)[] _subjects =
    [
        ("location", ["I live in ", "Я живу в "]),
        ("employer", ["I work at ", "Я работаю в "]),
        ("name", ["My name is ", "Меня зовут "]),
        ("preference", ["I prefer ", "Я предпочитаю "]),
        ("decision", ["We decided to use ", "Мы решили использовать "])
    ];
}
