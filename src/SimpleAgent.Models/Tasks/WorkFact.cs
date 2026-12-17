using SimpleAgent.Models.Tasks;

namespace SimpleAgent.Hosting;

/// <summary>A verbatim passage linked to the source actually read during a bound lookup.</summary>
/// <param name="Id">Stable fact reference assigned in plan order.</param>
/// <param name="SourceId">Identifier of the matching tool observation.</param>
/// <param name="Quote">Literal text found in that observation.</param>
public sealed record WorkFact(string Id, string SourceId, string Quote)
{
    /// <summary>Gets the serialized fact reference.</summary>
    public string Id
    {
        get => Key.Value;
        init => Key = new FactId(value);
    }

    internal FactId Key { get; private init; } = new FactId(Id);

    /// <summary>Gets the serialized source reference.</summary>
    public string SourceId
    {
        get => SourceKey.Value;
        init => SourceKey = new SourceId(value);
    }

    internal SourceId SourceKey { get; private init; } = new SourceId(SourceId);

    /// <summary>Gets the literal passage in the linked observation.</summary>
    public string Quote { get; init; } = Quote;

    internal static WorkFact Create(FactId id, SourceId source, string quote) =>
        new(id.Value, source.Value, quote);

    internal static IEnumerable<FactId> References(int step) =>
        Enumerable.Range(1, MAX_FACTS).Select(ordinal => FactId.Create(step, ordinal));

    internal const int MAX_FACTS = 8;
}
