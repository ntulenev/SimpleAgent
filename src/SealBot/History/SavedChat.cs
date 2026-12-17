using System.Collections.Immutable;
using System.Text;
using System.Text.Json;

namespace SealBot;

/// <summary>A consistent local snapshot for reading, exporting or continuing a conversation.</summary>
/// <param name="Header">Model and revision of the saved conversation.</param>
/// <param name="Turns">Completed messages in send order.</param>
internal sealed record SavedChat(ChatHeader Header, ImmutableArray<ChatExchange> Turns)
{
    internal string Context()
    {
        // Only send recent visible text. Do not replay old tools, approvals, files or source metadata.
        var context = new List<string>();
        int remaining = CONTEXT_LIMIT;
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

    private const int MAX_TURNS = 12;
    private const int CONTEXT_LIMIT = 12000;
    private const int MIN_SPACE = 256;
    private static readonly JsonSerializerOptions _json = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
    };
}
