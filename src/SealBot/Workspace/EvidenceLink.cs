using SimpleAgent.Models.Documents;

namespace SealBot;

/// <summary>Links a claim to one passage within a single saved answer's reference namespace.</summary>
/// <param name="Chat">Conversation containing the answer.</param>
/// <param name="Position">One-based answer position within that conversation.</param>
/// <param name="Reference">Local marker such as L1.</param>
/// <param name="Source">Original source fragment, absent for invented markers.</param>
/// <param name="Citation">Claim and verification, absent for uncited passages.</param>
/// <param name="Parent">Reference that led to this passage.</param>
/// <param name="Version">Fingerprint of the source at retrieval time.</param>
internal sealed record EvidenceLink(ChatHeader Chat, int Position, string Reference, KnowledgePassage? Source,
    LibraryCitation? Citation, string? Parent, SourceVersion? Version)
{
    internal static IEnumerable<EvidenceLink> ForAnswer(ChatHeader chat, int position, ChatExchange turn)
    {
        if (turn.Evidence is not { } evidence)
        {
            yield break;
        }
        var citations = LibraryCitation.Inspect(turn.Answer, evidence.Passages);
        var excerpts = evidence.Passages.Select(LibraryExcerpt.At).ToDictionary(item => item.Reference);
        var parents = evidence.Report.Parents;
        var versions = evidence.Report.Versions;
        int i = 0;
        foreach (var excerpt in evidence.Passages.Select(LibraryExcerpt.At))
        {
            string id = excerpt.Reference;
            var parent = !parents.IsDefaultOrEmpty && i < parents.Length ? parents[i] : null;
            var version = i < versions.Length ? versions[i] : null;
            foreach (var citation in citations.Where(item => item.Reference == id).DefaultIfEmpty())
            {
                yield return new EvidenceLink(chat, position, id, excerpt.Passage, citation, parent, version);
            }
            i++;
        }
        foreach (var citation in citations.Where(item => !excerpts.ContainsKey(item.Reference)))
        {
            yield return new EvidenceLink(chat, position, citation.Reference, null, citation, null, null);
        }
    }

    public string Label => $"{Chat.Title} · #{Position} · [{Reference}] · {Citation?.Verdict.Status ?? "retrieved"}";

    public string Details => string.Join(Environment.NewLine, new[]
    {
        Citation?.Claim,
        Citation?.Summary,
        Parent is null ? null : $"Found via [{Parent}]",
        Source is null ? "Unknown source" : $"{Source.Document} · {Source.Location}",
        Source?.Text,
        Version is null ? null : $"SHA-256 · {Version.Digest}"
    }.Where(value => !string.IsNullOrEmpty(value)));
}
