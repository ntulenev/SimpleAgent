using System.Collections.Immutable;

namespace SealBot;

/// <summary>Freezes a project's transcripts and answer-scoped evidence links for display or reporting.</summary>
/// <param name="Project">The checked project revision.</param>
/// <param name="Chats">Members at their checked revisions, without retained attachment bytes.</param>
internal sealed record ResearchSnapshot(ResearchProject Project, ImmutableArray<SavedChat> Chats)
{
    internal ImmutableArray<EvidenceLink> Links => [.. Chats.SelectMany(chat =>
        chat.Turns.SelectMany((turn, index) => EvidenceLink.ForAnswer(chat.Header, index + 1, turn)))];

    internal ImmutableArray<ProjectSource> Sources
    {
        get
        {
            var items = ImmutableArray.CreateBuilder<ProjectSource>();
            foreach (var chat in Chats)
            {
                int position = 0;
                foreach (var turn in chat.Turns)
                {
                    position++;
                    var documents = turn.Settings?.Names.Select(name => $"Attachment · {name}") ?? [];
                    var passages = turn.Evidence?.Passages.Select(item =>
                        $"Library · {item.Document} · {item.Location}") ?? [];
                    foreach (string source in turn.Sources.Concat(documents).Concat(passages).Distinct())
                    {
                        items.Add(new ProjectSource(chat.Header, position, source));
                    }
                }
            }
            return items.ToImmutable();
        }
    }

    internal int Unavailable => Chats.Sum(chat => chat.Turns.Count(turn => turn.EvidenceUnavailable));
}
