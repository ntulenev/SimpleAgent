namespace SealBot;

/// <summary>Shows one visible exchange and its retention status in the context dialog.</summary>
/// <param name="Position">One-based exchange number in the current chat.</param>
/// <param name="Turn">The original visible message pair.</param>
/// <param name="Pinned">Whether compaction preserves this pair verbatim.</param>
internal sealed record ContextItem(int Position, ChatExchange Turn, bool Pinned)
{
    public string Label => (Pinned ? "★ Pinned · " : "") + $"#{Position}  {Preview(Turn.Question)}";
    public string Answer => Preview(Turn.Answer);
    public string Detail => Label + Environment.NewLine + Answer;

    private static string Preview(string text) => ChatSummary.Clip(text, PREVIEW_LENGTH).ReplaceLineEndings(" ");

    private const int PREVIEW_LENGTH = 180;
}
