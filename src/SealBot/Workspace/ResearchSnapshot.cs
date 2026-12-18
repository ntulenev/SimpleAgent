using System.Collections.Immutable;

namespace SealBot;

/// <summary>Freezes a project's transcripts and answer-scoped evidence links for display or reporting.</summary>
/// <param name="Project">The checked project revision.</param>
/// <param name="Chats">Members at their checked revisions, without retained attachment bytes.</param>
internal sealed record ResearchSnapshot(ResearchProject Project, ImmutableArray<SavedChat> Chats)
{
    internal ImmutableArray<EvidenceLink> Links => [.. Chats.SelectMany(chat =>
        chat.Turns.SelectMany((turn, index) => EvidenceLink.ForAnswer(chat.Header, index + 1, turn)))];

    internal int Unavailable => Chats.Sum(chat => chat.Turns.Count(turn => turn.EvidenceUnavailable));
}
