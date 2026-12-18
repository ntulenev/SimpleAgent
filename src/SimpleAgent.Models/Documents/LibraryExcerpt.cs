namespace SimpleAgent.Models.Documents;

/// <summary>A model-visible excerpt with a reference scoped to the current question.</summary>
/// <param name="Reference">The short local reference.</param>
/// <param name="Passage">The verified excerpt without file paths.</param>
public sealed record LibraryExcerpt(string Reference, KnowledgePassage Passage)
{
    /// <summary>Assigns the same reference in prompts, tool results and the answer view.</summary>
    /// <param name="passage">Validated literal passage.</param>
    /// <param name="index">Zero-based position in this question's evidence list.</param>
    public static LibraryExcerpt At(KnowledgePassage passage, int index)
    {
        ArgumentNullException.ThrowIfNull(passage);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        return new LibraryExcerpt(FormattableString.Invariant($"L{index + 1}"), passage);
    }
}
