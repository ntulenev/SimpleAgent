using System.Collections.Immutable;
using System.Text.Json;

namespace SealBot;

/// <summary>Builds a bounded reference from a complete, immutable prefix of the displayed conversation.</summary>
internal static class ChatReplay
{
    internal static string Build(ImmutableArray<ChatExchange> turns, bool compact = false,
        int limit = CONTEXT_LIMIT)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, MIN_LIMIT);
        int summaryLimit = Math.Min(SUMMARY_LIMIT, limit / SUMMARY_DIVISOR);
        int keep = compact ? COMPACT_TURNS : MAX_TURNS;
        var recent = Recent(turns, limit, keep);
        if (recent.Count < turns.Length)
        {
            recent = Recent(turns, limit - summaryLimit - Environment.NewLine.Length, keep);
            int earlier = turns.Length - recent.Count;
            recent.Add(ChatSummary.Extract(turns, earlier, summaryLimit, _json));
        }
        recent.Reverse();
        return string.Join(Environment.NewLine, recent);
    }

    private static List<string> Recent(ImmutableArray<ChatExchange> turns, int remaining, int keep)
    {
        var context = new List<string>();
        for (int index = turns.Length - 1; index >= 0 && context.Count < keep; index--)
        {
            var turn = turns[index];
            int limit = remaining / 2;
            string pair;
            do
            {
                pair = JsonSerializer.Serialize(new
                {
                    question = ChatSummary.Clip(turn.Question, limit),
                    answer = ChatSummary.Clip(turn.Answer, limit)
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

    internal const int MIN_LIMIT = 512;
    internal const int CONTEXT_LIMIT = 12_000;
    private const int SUMMARY_DIVISOR = 2;
    private const int SUMMARY_LIMIT = 2_400;
    private const int COMPACT_TURNS = 3;
    private const int MAX_TURNS = 12;
    private const int MIN_SPACE = 256;
    private static readonly JsonSerializerOptions _json = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
    };
}
