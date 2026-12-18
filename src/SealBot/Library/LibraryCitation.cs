using System.Collections.Immutable;
using System.Text.RegularExpressions;
using SimpleAgent.Models.Documents;

namespace SealBot;

/// <summary>Links a marker in a displayed answer to the exact quotation immediately before it.</summary>
/// <param name="Reference">The marker without brackets.</param>
/// <param name="Quote">The literal text attributed to the source, if supplied.</param>
/// <param name="Verdict">The outcome against this question's final set of passages.</param>
internal sealed record LibraryCitation(string Reference, string Quote, LibraryVerdict Verdict)
{
    internal static ImmutableArray<LibraryCitation> Inspect(string answer, IReadOnlyList<KnowledgePassage> passages)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(passages);
        var results = ImmutableArray.CreateBuilder<LibraryCitation>();
        foreach (Match match in _citation.Matches(answer))
        {
            string id = match.Groups[REFERENCE].Value;
            string quote = match.Groups[QUOTE].Value;
            bool bare = quote.Length == 0 && passages.Select(LibraryExcerpt.At).Any(item => item.Reference == id);
            var verdict = bare ? new LibraryVerdict(UNQUOTED, []) : LibraryEvidence.Check(passages, id, quote);
            results.Add(new LibraryCitation(id, quote, verdict));
        }
        return results.ToImmutable();
    }

    internal string Summary => Verdict.Conflicts.IsEmpty ? $"[{Reference}] {Verdict.Status}"
        : $"[{Reference}] {Verdict.Status} with {string.Join(", ", Verdict.Conflicts)}";

    internal const string UNQUOTED = "unquoted";
    private const string REFERENCE = "id";
    private const string QUOTE = "quote";
    private static readonly Regex _citation = new(
        """(?:(?:"(?<quote>[^"\r\n]+)"|“(?<quote>[^”\r\n]+)”|«(?<quote>[^»\r\n]+)»)\s*)?\[(?<id>L[0-9]+)\]""",
        RegexOptions.NonBacktracking);
}
