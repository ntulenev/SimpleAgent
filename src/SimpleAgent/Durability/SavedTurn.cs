using System.Collections.Immutable;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Durability;

/// <summary>Stores one provider response and its completed operations in provider call order.</summary>
/// <param name="Id">The provider continuation identifier.</param>
/// <param name="Calls">The original ordered function requests.</param>
/// <param name="Answer">The visible provider text.</param>
/// <param name="Sources">The references associated with this response.</param>
/// <param name="Tokens">The reported total usage, when available.</param>
/// <param name="Searches">Hosted search outcomes included in the dispatch budget.</param>
internal sealed record SavedTurn(string Id, ImmutableArray<FunctionCall> Calls, string Answer,
    ImmutableArray<SourceCitation> Sources, int? Tokens, ImmutableArray<string> Searches)
{
    internal ModelTurn Restore() => new(new ResponseId(Id), Calls, Answer, Sources, Tokens, Searches);

    public ImmutableDictionary<string, SavedResult> Results { get; init; } =
        ImmutableDictionary<string, SavedResult>.Empty;
}
