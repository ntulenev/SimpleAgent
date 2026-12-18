using System.Collections.Immutable;

namespace SealBot;

/// <summary>Describes the textual support available for a single proposed quotation.</summary>
/// <param name="Status">Outcome of the exact quote check.</param>
/// <param name="Conflicts">References containing different values for a quoted field.</param>
internal sealed record LibraryVerdict(string Status, ImmutableArray<string> Conflicts)
{
    internal const string MISSING = "unsupported";
    internal const string MATCH = "matched";
    internal const string CONFLICT = "conflict";
}
