using System.Collections.Immutable;

namespace SealBot;

/// <summary>A completed exchange without tool payloads, local paths or provider session identifiers.</summary>
/// <param name="Question">Submitted message.</param>
/// <param name="Answer">Final answer displayed after any review.</param>
/// <param name="Sources">Citation labels and addresses from the final result.</param>
/// <param name="Model">Provider model selected for this answer.</param>
internal sealed record ChatExchange(string Question, string Answer, ImmutableArray<string> Sources, string Model)
{
    internal ChatEvidence? Evidence { get; init; }
    internal bool EvidenceUnavailable { get; init; }
    internal ChatSelection? Selection { get; init; }
    internal ChatSettings? Settings { get; init; }
    internal ImmutableArray<ChatFile> Files { get; init; } = [];
}
