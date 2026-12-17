using System.Collections.Immutable;
using SimpleAgent.Models.Runs;

namespace SimpleAgent.Models.Turns;

/// <summary>A completed provider turn with an answer, pending calls or a reported search failure.</summary>
public sealed class ModelTurn
{
    /// <summary>Validates the turn and snapshots its pending work and citations.</summary>
    /// <param name="id">The identifier used to continue this response.</param>
    /// <param name="calls">Pending functions in provider order.</param>
    /// <param name="answer">Visible text, including a refusal when present.</param>
    /// <param name="sources">Formatted source references.</param>
    /// <param name="tokens">Reported usage, or null when unavailable.</param>
    public ModelTurn(ResponseId id, IEnumerable<FunctionCall> calls, string answer, IEnumerable<SourceCitation> sources,
        int? tokens)
        : this(id, calls, answer, sources, tokens, [])
    {
    }

    /// <summary>Snapshots the model response, including the outcomes of hosted web searches.</summary>
    /// <param name="id">The identifier used to continue this response.</param>
    /// <param name="calls">Pending functions in provider order.</param>
    /// <param name="answer">Visible text, including a refusal when present.</param>
    /// <param name="sources">Formatted source references.</param>
    /// <param name="tokens">Reported usage, or null when unavailable.</param>
    /// <param name="searchStatuses">Provider statuses for hosted web searches observed in this response.</param>
    public ModelTurn(ResponseId id, IEnumerable<FunctionCall> calls, string answer, IEnumerable<SourceCitation> sources,
        int? tokens, IEnumerable<string> searchStatuses)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(calls);
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(sources);
        if (tokens < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tokens));
        }

        ArgumentNullException.ThrowIfNull(searchStatuses);
        SearchStatuses = [.. searchStatuses];
        if (SearchStatuses.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("Expected a status for each hosted search.", nameof(searchStatuses));
        }

        Id = id;
        Calls = [.. calls];
        if (Calls.IsEmpty && string.IsNullOrWhiteSpace(answer) && !AllSearchesFailed)
        {
            throw new ArgumentException("The response contained no answer, local tool call or search failure.",
                nameof(answer));
        }

        var ids = new HashSet<ToolCallId>();
        if (Calls.Any(call => call is null || !ids.Add(call.Id)))
        {
            throw new ArgumentException("Each pending function must have a unique call ID.", nameof(calls));
        }

        Answer = answer;
        Sources = [.. sources];
        if (Sources.Contains(null!))
        {
            throw new ArgumentException("A source citation cannot be null.", nameof(sources));
        }

        Tokens = tokens;
    }

    /// <summary>Maps a checked review to the actual answer displayed to the user.</summary>
    /// <param name="id">Independent provider response.</param>
    /// <param name="draft">Original answer retained unless a correction passed validation.</param>
    /// <param name="decision">Validated review outcome.</param>
    /// <param name="tokens">Reported usage for this review.</param>
    public static ModelTurn FromReview(ResponseId id, string draft, ReviewDecision decision, int? tokens) =>
        FromReview(id, draft, decision, tokens, null, null);

    /// <summary>Maps a checked review to the actual answer displayed to the user.</summary>
    /// <param name="id">Independent provider response.</param>
    /// <param name="draft">Original answer retained unless a correction passed validation.</param>
    /// <param name="decision">Validated review outcome.</param>
    /// <param name="tokens">Reported usage for this review.</param>
    /// <param name="input">Reported prompt token count.</param>
    /// <param name="output">Reported generated token count.</param>
    public static ModelTurn FromReview(ResponseId id, string draft, ReviewDecision decision, int? tokens,
        long? input, long? output)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(decision);
        string answer = decision.Verdict == ReviewVerdict.Correct
            ? decision.Correction ?? throw new ArgumentException("Missing correction.", nameof(decision)) : draft;
        return new ModelTurn(id, [], answer, [], tokens)
        {
            Review = decision,
            InputTokens = input,
            OutputTokens = output
        };
    }

    private void ValidateCounts(long? input, long? output)
    {
        if (!new TokenUsage(input, output, Tokens).IsConsistent)
        {
            throw new ArgumentException("Model token counts must be nonnegative and agree with the reported total.");
        }
    }

    /// <summary>Gets the provider-reported input token count when available.</summary>
    public long? InputTokens
    {
        get;
        init
        {
            ValidateCounts(value, OutputTokens);
            field = value;
        }
    }

    /// <summary>Gets the provider-reported output token count when available.</summary>
    public long? OutputTokens
    {
        get;
        init
        {
            ValidateCounts(InputTokens, value);
            field = value;
        }
    }

    /// <summary>Gets the structured decision for a review turn.</summary>
    public ReviewDecision? Review { get; private init; }

    /// <summary>Gets the response identifier.</summary>
    public ResponseId Id { get; }
    /// <summary>Gets the pending functions in provider order.</summary>
    public ImmutableArray<FunctionCall> Calls { get; }
    /// <summary>Gets the visible assistant text.</summary>
    public string Answer { get; }
    /// <summary>Gets the cited sources.</summary>
    public ImmutableArray<SourceCitation> Sources { get; }
    /// <summary>Gets the statuses of hosted searches reported in this completed response.</summary>
    public ImmutableArray<string> SearchStatuses { get; }
    /// <summary>Gets whether every reported hosted search failed or was incomplete.</summary>
    public bool AllSearchesFailed => !SearchStatuses.IsEmpty
        && SearchStatuses.All(status => status is "failed" or "incomplete");
    /// <summary>Gets the reported token count.</summary>
    public int? Tokens { get; }
}
