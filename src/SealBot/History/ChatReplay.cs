using System.Collections.Immutable;
using System.Text.Json;

namespace SealBot;

/// <summary>Builds a bounded reference from a complete, immutable prefix of the displayed conversation.</summary>
internal static class ChatReplay
{
    internal static string Build(ImmutableArray<ChatExchange> turns, bool compact = false,
        int limit = CONTEXT_LIMIT, ImmutableSortedSet<int>? pins = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, MIN_LIMIT);
        pins ??= [];
        string pinned = Pinned(turns, pins);
        int space = pinned.Length == 0 ? limit : limit - pinned.Length - Environment.NewLine.Length;
        space = Math.Max(MIN_LIMIT, space);
        int summaryLimit = Math.Min(SUMMARY_LIMIT, space / SUMMARY_DIVISOR);
        int keep = compact ? COMPACT_TURNS : MAX_TURNS;
        var recent = Recent(turns, space, keep, pins, out int earlier);
        if (earlier > 0)
        {
            recent = Recent(turns, space - summaryLimit - Environment.NewLine.Length, keep, pins, out earlier);
            recent.Add(ChatSummary.Extract(turns, earlier, summaryLimit, _json, pins));
        }
        if (pinned.Length > 0)
        {
            recent.Add(pinned);
        }
        recent.Reverse();
        return string.Join(Environment.NewLine, recent);
    }

    internal static string Pinned(ImmutableArray<ChatExchange> turns, ImmutableSortedSet<int> pins)
    {
        var lines = new List<string>();
        int available = PIN_LIMIT;
        foreach (int position in pins)
        {
            var turn = turns[position - 1];
            if (turn.Question.Length > available || turn.Answer.Length > available)
            {
                throw new InvalidOperationException(PIN_WARNING);
            }
            string pair = JsonSerializer.Serialize(new
            {
                pinned = position,
                question = turn.Question,
                answer = turn.Answer
            }, _json);
            available -= pair.Length + Environment.NewLine.Length;
            if (available < 0)
            {
                throw new InvalidOperationException(PIN_WARNING);
            }
            lines.Add(pair);
        }
        return string.Join(Environment.NewLine, lines);
    }

    private static List<string> Recent(ImmutableArray<ChatExchange> turns, int remaining, int keep,
        ImmutableSortedSet<int> pins, out int earlier)
    {
        var context = new List<string>();
        earlier = turns.Length;
        while (earlier > 0 && context.Count < keep)
        {
            int position = earlier--;
            if (pins.Contains(position))
            {
                continue;
            }
            var turn = turns[position - 1];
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
    private const int PIN_LIMIT = 4_000;
    private const string PIN_WARNING =
        "Pinned exchanges must fit in 4,000 encoded characters. Unpin an exchange or choose a shorter one.";
    private const int SUMMARY_LIMIT = 2_400;
    private const int COMPACT_TURNS = 3;
    private const int MAX_TURNS = 12;
    private const int MIN_SPACE = 256;
    private static readonly JsonSerializerOptions _json = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
    };
}
