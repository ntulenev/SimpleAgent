using SimpleAgent.Models.Tasks;

namespace SimpleAgent.Hosting;

/// <summary>A model assertion with a locally matched quotation when available.</summary>
/// <param name="Claim">Statement in the step answer.</param>
/// <param name="Quote">Text supplied for comparison with the observed output.</param>
/// <param name="SourceId">Resolved observation identifier, absent for unmatched assertions.</param>
public sealed record WorkClaim(string Claim, string Quote, string? SourceId)
{
    /// <summary>Gets the serialized source reference.</summary>
    public string? SourceId
    {
        get => SourceKey?.Value;
        init => SourceKey = value is null ? null : new SourceId(value);
    }

    internal SourceId? SourceKey { get; private init; } = SourceId is null ? null : new SourceId(SourceId);

    internal static WorkClaim Resolve(string claim, string quote, SourceId? source) =>
        new(claim, quote, source?.Value);
}
