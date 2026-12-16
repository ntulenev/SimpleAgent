namespace SimpleAgent.Terminal;

/// <summary>Compares validated recordings without printing any text from either file.</summary>
internal static class TraceComparison
{
    internal static string Compare(string before, string after)
    {
        var left = TraceRecording.Read(before);
        var right = TraceRecording.Read(after);
        var first = Stages(left);
        var second = Stages(right);
        var revision = Revision(left);
        var next = Revision(right);
        string prompts = revision is null || next is null ? "unknown" : Change(revision == next);
        return string.Join(Environment.NewLine,
            $"Question    {Change(left[0].Text == right[0].Text)}",
            $"Model       {Change(left[0].Label == right[0].Label)}",
            $"Prompts     {prompts}",
            $"Model turns {Delta(first.Count(IsTurn), second.Count(IsTurn))}",
            $"Tool calls  {Delta(first.Count(IsTool), second.Count(IsTool))}",
            $"Stage order {Change(first.SequenceEqual(second))}",
            $"Elapsed ms  {Delta(left[^1].Milliseconds, right[^1].Milliseconds)}",
            $"Answer      {Change(Answer(left) == Answer(right))}");
    }

    private static string[] Stages(IReadOnlyList<TraceEntry> events) =>
        events.Where(entry => entry.Kind == TraceKind.Stage).Select(entry => entry.Label).ToArray();

    private static bool IsTurn(string stage) => stage.StartsWith(MODEL_PREFIX, StringComparison.Ordinal);

    private static bool IsTool(string stage) => !IsTurn(stage) && stage != "Checkpoint";

    private static string? Revision(IReadOnlyList<TraceEntry> events) =>
        events.FirstOrDefault(e => e.Kind == TraceKind.Detail && e.Label == PROMPTS)?.Text;

    private static string Answer(IReadOnlyList<TraceEntry> events) => events.Single(e =>
        e.Kind == TraceKind.Answer).Text;

    private static string Change(bool same) => same ? "same" : "changed";

    private static string Delta(long before, long after) =>
        FormattableString.Invariant($"{before} -> {after} ({after - before:+0;-0;0})");

    internal const string PROMPTS = "Prompt revision";
    internal const string MODEL_PREFIX = "Model turn ";
}
