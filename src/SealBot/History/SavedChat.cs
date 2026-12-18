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
        var context = Recent(CONTEXT_LIMIT);
        if (context.Count < Turns.Length)
        {
            context = Recent(CONTEXT_LIMIT - SUMMARY_LIMIT);
            AddEarlierNotes(context);
        }
        context.Reverse();
        return string.Join(Environment.NewLine, context);
    }

    private List<string> Recent(int remaining)
    {
        var context = new List<string>();
        for (int index = Turns.Length - 1; index >= 0 && context.Count < MAX_TURNS; index--)
        {
            var turn = Turns[index];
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
        return context;
    }

    private void AddEarlierNotes(ICollection<string> context)
    {
        // Keep the original question even when a few large answers displace it.
        string goal = Note(Turns[0]);
        int available = SUMMARY_LIMIT - goal.Length - Environment.NewLine.Length;
        for (int index = Turns.Length - context.Count - 1; index > 0; index--)
        {
            string note = Note(Turns[index]);
            available -= note.Length + Environment.NewLine.Length;
            if (available < 0)
            {
                break;
            }
            context.Add(note);
        }
        context.Add(goal);
    }

    private static string Note(ChatExchange turn) => JsonSerializer.Serialize(new
    {
        earlierQuestion = Clip(turn.Question, NOTE_LENGTH),
        earlierAnswer = Clip(turn.Answer, NOTE_LENGTH)
    }, _json);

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
