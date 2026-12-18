using System.Collections.Immutable;
using System.IO;
using System.Text.Json.Serialization;
using SimpleAgent.Models.Documents;

namespace SealBot;

/// <summary>A saved set of local paths with no persisted document or instruction content.</summary>
/// <param name="Name">The user-facing library name.</param>
/// <param name="Documents">The absolute source paths in file selection order.</param>
/// <param name="Skill">An optional path to the exact SKILL.md manifest.</param>
internal sealed record LibraryEntry(string Name, ImmutableArray<string> Documents, string? Skill)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Indexed { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Folder { get; init; }

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > MAX_NAME || Name.Any(char.IsControl)
            || Documents.IsDefault
            || Documents.Length > (Indexed ? LibraryFiles.MAX_FILES : KnowledgeBase.MAX_DOCUMENTS)
            || (Documents.Length == 0 && Skill is null && Folder is null)
            || Folder is not null && (!Indexed || !LocalPath(Folder)))
        {
            throw new ArgumentException("Give the library a name and choose documents or a skill.");
        }
        if (Skill is not null && (!LocalPath(Skill)
            || !string.Equals(Path.GetFileName(Skill), MANIFEST, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("Choose a local SKILL.md file.");
        }
        if (Documents.Any(path => !LocalPath(path)
            || !LibraryFiles.Supported(path)))
        {
            throw new ArgumentException("Choose local TXT, MD, PDF or DOCX files.");
        }
    }

    private static bool LocalPath(string path) => !string.IsNullOrWhiteSpace(path)
        && Path.IsPathFullyQualified(path) && !new Uri(path).IsUnc && Path.GetFullPath(path) == path;

    internal const int MAX_NAME = 48;
    internal const string MANIFEST = "SKILL.md";
}
