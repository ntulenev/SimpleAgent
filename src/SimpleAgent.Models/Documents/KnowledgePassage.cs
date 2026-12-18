using System.Globalization;

namespace SimpleAgent.Models.Documents;

/// <summary>A bounded, untrusted passage from a user-selected knowledge base.</summary>
/// <param name="Document">Source filename without its directory.</param>
/// <param name="Location">Page, Word paragraph or text offset within the source.</param>
/// <param name="Text">The literal matched text and its surrounding context.</param>
public sealed record KnowledgePassage(string Document, string Location, string Text)
{
    /// <summary>Returns a literal subrange and advances its source offset by the exact amount removed.</summary>
    /// <param name="start">Zero-based start within this excerpt.</param>
    /// <param name="length">Length of the retained text in UTF-16 code units.</param>
    public KnowledgePassage Slice(int start, int length)
    {
        int split = Location.LastIndexOf(OFFSET, StringComparison.Ordinal);
        if (split < 0 || !int.TryParse(Location.AsSpan(split + OFFSET.Length), CultureInfo.InvariantCulture,
            out int position))
        {
            throw new InvalidOperationException("The passage has no source offset.");
        }
        var location = Location[..split] + OFFSET + checked(position + start).ToString(CultureInfo.InvariantCulture);
        return new KnowledgePassage(Document, location, Text.Substring(start, length));
    }

    internal bool Contains(KnowledgePassage excerpt)
    {
        if (string.IsNullOrEmpty(excerpt.Text) || excerpt.Location is null)
        {
            return false;
        }
        int split = Location.LastIndexOf(OFFSET, StringComparison.Ordinal) + OFFSET.Length;
        if (!excerpt.Location.StartsWith(Location[..split], StringComparison.Ordinal)
            || !int.TryParse(excerpt.Location.AsSpan(split), CultureInfo.InvariantCulture, out int offset))
        {
            return false;
        }
        long relative = (long)offset - int.Parse(Location.AsSpan(split), CultureInfo.InvariantCulture);
        return relative >= 0 && relative + excerpt.Text.Length <= Text.Length
            && Slice((int)relative, excerpt.Text.Length) == excerpt;
    }

    internal const string OFFSET = " · offset ";
}
