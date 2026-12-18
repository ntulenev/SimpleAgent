using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Turns;

namespace SealBot;

/// <summary>Holds only the selected chunks and the index statistics for one request.</summary>
/// <param name="Summary">Committed scan statistics.</param>
/// <param name="Matches">Ranked results with source digests.</param>
internal sealed record LibraryResult(IndexSummary Summary, ImmutableArray<IndexedPassage> Matches)
{
    internal static async Task<Attachment> LoadAsync(IndexedPassage match, IAttachmentLoader loader,
        CancellationToken token)
    {
        var data = await LibraryScan.ReadAsync(match.Path, token);
        if (Convert.ToHexString(SHA256.HashData(data)) != match.Digest)
        {
            throw new InvalidDataException("A library file changed during retrieval. Please retry.");
        }
        using var stream = new MemoryStream(data, writable: false);
        return await loader.ReadAsync(stream, match.Passage.Document, true, token);
    }

    internal async Task<AgentTask> CreateTaskAsync(string question, IReadOnlyList<Attachment> attachments,
        ResponseId? previous, IAttachmentLoader loader, CancellationToken token)
    {
        var documents = attachments.ToList();
        foreach (var match in Matches.DistinctBy(item => item.Path))
        {
            token.ThrowIfCancellationRequested();
            var file = await LoadAsync(match, loader, token);
            if (documents.Any(other => string.Equals(other.Name, file.Name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException("Choose distinct names for the library and attached documents.");
            }
            documents.Add(file);
        }
        return AgentTask.ForChat(question, documents, previous)
            .WithPassages(Matches.Select(item => item.Passage), token);
    }
}
