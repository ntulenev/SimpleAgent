using System.Collections.Immutable;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Models.Documents;

/// <summary>Ranks passages from a fixed set of searchable document snapshots without calling a model.</summary>
public sealed class KnowledgeBase
{
    /// <summary>Captures the local documents selected for this chat.</summary>
    /// <param name="documents">Text, Markdown, selectable PDF or Word documents with distinct names.</param>
    public KnowledgeBase(IEnumerable<Attachment> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        Documents = [.. documents.Take(MAX_DOCUMENTS + 1)];
        if (Documents.Length > MAX_DOCUMENTS || Documents.Any(item => item is null
            || (!item.CanFindEvidence && item.Word is null)))
        {
            throw new ArgumentException($"Choose up to {MAX_DOCUMENTS} searchable TXT, MD, PDF or DOCX files.");
        }
        if (Documents.DistinctBy(item => item.Name, StringComparer.OrdinalIgnoreCase).Count() != Documents.Length)
        {
            throw new ArgumentException("Choose documents with distinct filenames.");
        }
    }

    /// <summary>Returns the best passage per document, ranked by distinct question terms in a short span.</summary>
    /// <param name="question">The current user question.</param>
    /// <param name="token">Cancels local ranking between passages.</param>
    public ImmutableArray<KnowledgePassage> Search(string question, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(question);
        token.ThrowIfCancellationRequested();
        var query = new EvidenceQuery(question);
        var matches = new List<(int Score, KnowledgePassage Passage)>();
        foreach (var document in Documents)
        {
            int best = 0;
            KnowledgePassage? passage = null;
            foreach (var (location, text) in Sections(document))
            {
                token.ThrowIfCancellationRequested();
                var (score, position) = query.Locate(text);
                if (score <= best)
                {
                    continue;
                }
                best = score;
                int start = Math.Max(0, position - LEADING_CONTEXT);
                if (start > 0 && char.IsLowSurrogate(text[start]))
                {
                    start--;
                }
                int end = Math.Min(text.Length, start + PASSAGE_LENGTH);
                if (end < text.Length && char.IsLowSurrogate(text[end]))
                {
                    end--;
                }
                passage = new(document.Name, $"{location} · offset {start}", text[start..end]);
            }
            if (passage is not null)
            {
                matches.Add((best, passage));
            }
        }
        return [.. matches.OrderByDescending(match => match.Score).Take(MAX_MATCHES).Select(match => match.Passage)];
    }

    private static IEnumerable<(string Location, string Text)> Sections(Attachment document)
    {
        if (document.Word is { } word)
        {
            return word.Passages.Select(item => (item.Location, item.Text));
        }
        if (document.Pdf is { } pdf)
        {
            return pdf.Pages.Select((page, index) => ($"Page {index + 1}", page));
        }
        return [("Text", document.Content)];
    }

    /// <summary>Gets the files available to the chat's normal document tools.</summary>
    public ImmutableArray<Attachment> Documents { get; }

    /// <summary>Maximum number of reusable documents in one knowledge base.</summary>
    public const int MAX_DOCUMENTS = 12;
    private const int MAX_MATCHES = 3;
    private const int LEADING_CONTEXT = 80;
    private const int PASSAGE_LENGTH = 480;
}
