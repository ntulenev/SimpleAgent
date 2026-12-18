using System.Security.Cryptography;
using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Turns;

namespace SealBot;

/// <summary>Holds a reviewed skill and either fixed documents or an approved local index.</summary>
/// <param name="Entry">Source locations chosen by the user.</param>
/// <param name="Knowledge">Validated, immutable document snapshots.</param>
/// <param name="Preview">The skill text explicitly approved in the editor.</param>
internal sealed record ChatLibrary(LibraryEntry Entry, KnowledgeBase Knowledge, string? Preview)
{
    internal LibraryIndex? Index { get; init; }
    internal IndexSummary? Summary { get; init; }

    internal string Fingerprint => Stamp(Entry, Preview);

    internal static string Stamp(LibraryEntry entry, string? preview) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { entry, preview })));

    internal AgentTask CreateTask(string question, IReadOnlyList<Attachment> files, ResponseId? previous,
        CancellationToken token)
    {
        var combined = files.Concat(Knowledge.Documents).ToArray();
        if (combined.DistinctBy(file => file.Name, StringComparer.OrdinalIgnoreCase).Count() != combined.Length)
        {
            throw new ArgumentException("Use different filenames for attachments and library documents.");
        }
        return AgentTask.ForChat(question, combined, previous).WithKnowledge(Knowledge, token);
    }
}
