using SimpleAgent.Models.Documents;

namespace SealBot;

/// <summary>Builds a plain research report without provider state, memory, attachment bytes or local paths.</summary>
internal static class WorkspaceReport
{
    internal static IReadOnlyList<ReportParagraph> Compose(ResearchSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var project = snapshot.Project;
        var blocks = new List<ReportParagraph>
        {
            new(project.Name, true),
            new($"Research report · {snapshot.Chats.Length} conversations · revision {project.Revision}"),
            new("Evidence is historical. Quote checks confirm wording only.")
        };
        if (!project.Details.Entries.IsEmpty)
        {
            blocks.Add(new("Research notebook", true));
            foreach (var entry in project.Details.Entries.OrderByDescending(item => item.Kind == NotebookKind.Finding))
            {
                blocks.Add(new(entry.Label));
            }
        }
        foreach (var chat in snapshot.Chats)
        {
            blocks.Add(new(chat.Header.Title, true));
            int position = 0;
            foreach (var turn in chat.Turns)
            {
                blocks.Add(new($"Question {++position} · {turn.Model}", true));
                blocks.Add(new(turn.Question));
                blocks.Add(new(turn.Answer));
                foreach (string source in turn.Sources)
                {
                    blocks.Add(new($"Source · {source}"));
                }
                if (turn.Evidence is null)
                {
                    blocks.Add(new("No saved library snapshot for this answer."));
                    continue;
                }
                foreach (var link in EvidenceLink.ForAnswer(chat.Header, position, turn))
                {
                    blocks.Add(new(link.Label, true));
                    blocks.Add(new(link.Details));
                }
            }
        }
        return blocks;
    }
}
