using System.Collections.Immutable;
using System.Text;

namespace SealBot;

/// <summary>A consistent local snapshot for reading, exporting or continuing a conversation.</summary>
/// <param name="Header">Model and revision of the saved conversation.</param>
/// <param name="Turns">Completed messages in send order.</param>
internal sealed record SavedChat(ChatHeader Header, ImmutableArray<ChatExchange> Turns)
{
    internal ChatSelection Selection { get; init; } = ChatSelection.Empty;
    internal bool ContextUnavailable { get; init; }
    internal bool FilesUnavailable { get; init; }
    internal ChatExchange? DraftTurn { get; init; }

    internal string Context() => ChatReplay.Build(Turns, Selection.Through > 0, pins: Selection.Pins);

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
}
