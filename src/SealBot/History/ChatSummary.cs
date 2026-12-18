using System.Collections.Immutable;
using System.Text.Json;

namespace SealBot;

/// <summary>Extracts bounded, attributed notes from earlier visible messages without inferring permissions.</summary>
internal static class ChatSummary
{
    internal static string Extract(ImmutableArray<ChatExchange> turns, int count, int limit,
        JsonSerializerOptions options, ImmutableSortedSet<int> pins)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, MINIMUM_SPACE);
        var sections = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        for (int index = count - 1; index >= 0; index--)
        {
            if (pins.Contains(index + 1))
            {
                continue;
            }
            Collect(turns[index].Question, index + 1, USER, sections);
            Collect(turns[index].Answer, index + 1, ASSISTANT, sections);
        }

        // Incidental numbers such as batch IDs must not displace explicitly reported facts.
        if (sections.Remove(NUMERIC_LINES, out var numeric))
        {
            sections.TryAdd(FACTS, numeric);
        }

        // Retain the newest note in each category before making room for older material.
        var notes = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        string goal = pins.Contains(1) ? string.Empty : Clip(turns[0].Question, GOAL_LENGTH);
        string Serialize() => JsonSerializer.Serialize(new { through = count, goal, notes }, options);
        while (Serialize().Length > limit)
        {
            goal = Clip(goal, goal.Length / SHRINK_FACTOR);
        }
        for (int rank = 0; rank < NOTES_PER_CATEGORY; rank++)
        {
            foreach (var (category, entries) in sections)
            {
                if (rank >= entries.Count)
                {
                    continue;
                }
                if (!notes.TryGetValue(category, out var selected))
                {
                    selected = [];
                    notes.Add(category, selected);
                }
                selected.Add(entries[rank]);
                if (Serialize().Length > limit)
                {
                    selected.RemoveAt(selected.Count - 1);
                    if (selected.Count == 0)
                    {
                        notes.Remove(category);
                    }
                }
            }
        }
        return Serialize();
    }

    private static void Collect(string text, int number, string speaker, IDictionary<string, List<string>> sections)
    {
        foreach (var part in text.AsSpan().Split(LINE_BREAK))
        {
            var line = text.AsSpan()[part].Trim();
            if (line.IsEmpty)
            {
                continue;
            }
            string excerpt = Clip(line[..Math.Min(line.Length, NOTE_LENGTH + 1)].ToString(), NOTE_LENGTH);
            string? category = Classify(excerpt);
            if (category is null)
            {
                continue;
            }
            if (!sections.TryGetValue(category, out var entries))
            {
                entries = [];
                sections.Add(category, entries);
            }
            if (entries.Count < NOTES_PER_CATEGORY)
            {
                entries.Add($"#{number} {speaker} · {excerpt}");
            }
        }
    }

    private static string? Classify(string excerpt)
    {
        foreach (var (category, cues) in _categories)
        {
            if (cues.Any(cue => excerpt.Contains(cue, StringComparison.OrdinalIgnoreCase)))
            {
                return category;
            }
        }
        return excerpt.Any(char.IsDigit) ? NUMERIC_LINES : null;
    }

    internal static string Clip(string text, int limit)
    {
        if (text.Length <= limit)
        {
            return text;
        }
        int end = limit > 0 && char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit;
        return text[..end] + "…";
    }

    private const int MINIMUM_SPACE = 128;
    private const int SHRINK_FACTOR = 2;
    private const int GOAL_LENGTH = 320;
    private const int NOTE_LENGTH = 180;
    private const int NOTES_PER_CATEGORY = 4;
    private const string USER = "user";
    private const string ASSISTANT = "assistant";
    private const char LINE_BREAK = '\n';
    private const string NUMERIC_LINES = "numericLines";
    private const string FACTS = "reportedFacts";
    private static readonly (string Category, string[] Cues)[] _categories =
    [
        ("constraints", ["constraint", "must ", "never ", "do not ", "only ", "нельзя", "только", "не делай"]),
        ("decisions", ["decision", "decided", "agreed", "we chose", "решили", "решение", "выбрали", "договорились"]),
        ("openItems", ["todo", "follow up", "next step", "pending", "?", "осталось", "нужно", "проверить"]),
        (FACTS, ["fact", "confirmed", "result", "факт", "подтверж", "результат"])
    ];
}
