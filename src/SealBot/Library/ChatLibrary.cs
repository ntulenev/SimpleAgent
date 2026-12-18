using SimpleAgent.Abstractions;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Turns;
using SimpleAgent.Skills;

namespace SealBot;

/// <summary>Freezes the selected files for all messages until the user applies another library.</summary>
/// <param name="Entry">Source locations chosen by the user.</param>
/// <param name="Knowledge">Validated, immutable document snapshots.</param>
/// <param name="Preview">The skill text explicitly approved in the editor.</param>
internal sealed record ChatLibrary(LibraryEntry Entry, KnowledgeBase Knowledge, string? Preview)
{
    internal string Fingerprint => Stamp(Entry, Preview);

    internal static string Stamp(LibraryEntry entry, string? preview) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { entry, preview })));

    internal static async Task<ChatLibrary> OpenAsync(LibraryEntry entry, string? preview, ISkillLoader skills,
        IAttachmentLoader attachments, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(skills);
        ArgumentNullException.ThrowIfNull(attachments);
        token.ThrowIfCancellationRequested();
        entry.Validate();
        if (entry.Skill is not null && skills.Preview(Path.GetDirectoryName(entry.Skill)!) != preview)
        {
            throw new InvalidOperationException("The skill changed. Select it again to review the new text.");
        }
        List<Attachment> files = [];
        foreach (var path in entry.Documents)
        {
            token.ThrowIfCancellationRequested();
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            {
                throw new ArgumentException("Choose regular documents instead of links.");
            }
            files.Add(await attachments.LoadAsync(path, token));
        }
        return new(entry, new KnowledgeBase(files), preview);
    }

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
