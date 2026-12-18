using System.Collections.Immutable;
using System.Text;
using System.Text.Json;

namespace SealBot;

/// <summary>A consistent local snapshot for reading, exporting or continuing a conversation.</summary>
/// <param name="Header">Model and revision of the saved conversation.</param>
/// <param name="Turns">Completed messages in send order.</param>
internal sealed record SavedChat(ChatHeader Header, ImmutableArray<ChatExchange> Turns)
{
    internal bool FilesUnavailable { get; init; }
    internal ChatExchange? DraftTurn { get; init; }

    internal string Context()
    {
        // Include only visible text. Keep tools, approvals and source metadata out of the replay.
        var context = new List<string>();
        int remaining = CONTEXT_LIMIT - (Turns.Length > MAX_TURNS ? SUMMARY_LIMIT : 0);
        foreach (var turn in Turns.Reverse().Take(MAX_TURNS))
        {
            int limit = remaining / 2;
            string pair;
            do
            {
                pair = JsonSerializer.Serialize(new
                {
                    question = Clip(turn.Question, limit),
                    answer = Clip(turn.Answer, limit)
                }, _json);
                limit /= 2;
            }
            while (pair.Length > remaining);
            context.Add(pair);
            remaining -= pair.Length + Environment.NewLine.Length;
            if (remaining < MIN_SPACE)
            {
                break;
            }
        }
        if (Turns.Length > MAX_TURNS)
        {
            // Reserve room for extractive notes from older exchanges, including the original goal.
            var older = Turns.Take(Turns.Length - context.Count).ToArray();
            int available = SUMMARY_LIMIT;
            var notes = new List<string>();
            foreach (var turn in older.Take(1).Concat(older.Skip(1).Reverse()))
            {
                string note = JsonSerializer.Serialize(new
                {
                    earlierQuestion = Clip(turn.Question, NOTE_LENGTH),
                    earlierAnswer = Clip(turn.Answer, NOTE_LENGTH)
                }, _json);
                available -= note.Length + Environment.NewLine.Length;
                if (available < 0)
                {
                    break;
                }
                notes.Add(note);
            }
            context.AddRange(notes.Skip(1));
            context.AddRange(notes.Take(1));
        }
        context.Reverse();
        return string.Join(Environment.NewLine, context);
    }

    private static string Clip(string text, int limit) => text.Length <= limit ? text : text[..limit] + "…";

    internal string Markdown()
    {
        var text = new StringBuilder().Append("# ").AppendLine(Header.Title).AppendLine()
            .Append("Model: ").AppendLine(Header.Model);
        foreach (var turn in Turns)
        {
            text.AppendLine().AppendLine("## You").AppendLine().AppendLine(turn.Question)
                .AppendLine().Append("## SealBot · ").AppendLine(turn.Model)
                .AppendLine().AppendLine(turn.Answer);
            if (!turn.Sources.IsEmpty)
            {
                text.AppendLine().AppendLine("### Sources").AppendLine();
                foreach (string source in turn.Sources)
                {
                    text.Append("- ").AppendLine(source);
                }
            }
        }
        return text.ToString();
    }

    private const int SUMMARY_LIMIT = 2400;
    private const int NOTE_LENGTH = 120;
    private const int MAX_TURNS = 12;
    private const int CONTEXT_LIMIT = 12000;
    private const int MIN_SPACE = 256;
    private static readonly JsonSerializerOptions _json = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
    };
}
