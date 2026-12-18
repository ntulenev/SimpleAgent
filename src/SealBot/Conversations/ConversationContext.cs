using System.Collections.Immutable;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;

namespace SealBot;

/// <summary>Tracks visible exchanges independently of provider continuations and attachment lifetimes.</summary>
internal sealed class ConversationContext
{
    internal static ConversationContext Restore(SavedChat chat)
    {
        ArgumentNullException.ThrowIfNull(chat);
        var context = new ConversationContext();
        foreach (var turn in chat.Turns)
        {
            context._turns.Add(Visible(turn.Question, turn.Answer));
        }
        if (context.Count > 0)
        {
            context.Install(chat.Context(), chat.Selection.Prefix(context.Count));
        }
        return context;
    }

    internal void Complete(string question, string answer)
    {
        _turns.Add(Visible(question, answer));
        _tokens += AgentHost.EstimateTextTokens(question) + (long)AgentHost.EstimateTextTokens(answer);
    }

    internal string Inspect(string draft, ContextBudget? last, int percent)
    {
        var replay = Prepare(draft, last, percent) ?? (Count == Through ? Reference : null);
        string continuation = replay is null
            ? "Continue the active thread. No local transcript will be injected."
            : $"Fresh continuation · about {AgentHost.EstimateTextTokens(replay):N0} reference tokens";
        string text = string.IsNullOrEmpty(draft) ? "(empty)" : draft;
        return $"{continuation}\nDraft\n{text}\n\nLocal reference\n{replay ?? "(none)"}";
    }

    internal string? Prepare(string question, ContextBudget? last, int percent)
    {
        if (Count > Through && !Selection.Pins.IsEmpty)
        {
            return Compact(last?.Window ?? DEFAULT_WINDOW, last?.Reserve ?? DEFAULT_RESERVE);
        }
        bool oversized = last?.Window is { } limit && _tokens + last.Value.Reserve >= limit;
        if (percent == 0 || Count == 0 || !oversized && (Count < MIN_EXCHANGES || Count == Through))
        {
            return null;
        }
        int window = last?.Window ?? DEFAULT_WINDOW;
        int reserve = last?.Reserve ?? DEFAULT_RESERVE;
        long estimate = Math.Max(_tokens + reserve, last?.Required ?? 0) + AgentHost.EstimateTextTokens(question);
        if (estimate < window * (long)percent / FULL_PERCENT && last?.Removed is not > 0)
        {
            return null;
        }
        var replay = Compact(window, reserve);
        return AgentHost.EstimateTextTokens(replay) < Math.Max(_tokens, last?.Input ?? 0) ? replay : null;
    }

    internal string Compact(int window, int reserve, ImmutableSortedSet<int>? pins = null)
    {
        var turns = _turns.ToImmutableArray();
        int limit = ChatReplay.CONTEXT_LIMIT;
        int target = Math.Max(0, window - reserve) / HEADROOM_FACTOR;
        while (true)
        {
            var replay = ChatReplay.Build(turns, true, limit, pins ?? Selection.Pins);
            if (limit == ChatReplay.MIN_LIMIT || AgentHost.EstimateTextTokens(replay) <= target)
            {
                return replay;
            }
            limit = Math.Max(ChatReplay.MIN_LIMIT, limit / HEADROOM_FACTOR);
        }
    }

    internal void Install(string replay, ChatSelection? selection = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replay);
        Reference = replay;
        Through = Count;
        Selection = selection ?? Selection with { Through = Count };
        _tokens = AgentHost.EstimateTextTokens(replay);
    }

    private static ChatExchange Visible(string question, string answer) => new(question, answer, [], string.Empty);

    internal int Count => _turns.Count;
    internal string? Reference { get; private set; }
    internal int Through { get; private set; }
    internal ChatSelection Selection { get; private set; } = ChatSelection.Empty;

    internal ImmutableArray<ContextItem> Items() =>
        [.. _turns.Select((turn, index) => new ContextItem(index + 1, turn, Selection.Pins.Contains(index + 1)))];

    internal bool Matches(ContextItem item) => item.Position > 0 && item.Position <= Count
        && ReferenceEquals(item.Turn, _turns[item.Position - 1]);

    internal const int DEFAULT_WINDOW = 32_768;
    internal const int DEFAULT_RESERVE = 1_024;
    private const int HEADROOM_FACTOR = 2;
    private const int MIN_EXCHANGES = 2;
    private const int FULL_PERCENT = 100;
    private readonly List<ChatExchange> _turns = [];
    private long _tokens;
}
