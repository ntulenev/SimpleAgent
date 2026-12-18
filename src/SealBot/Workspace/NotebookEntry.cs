namespace SealBot;

/// <summary>One manually curated project note, conclusion or question.</summary>
/// <param name="Id">Stable entry identifier within the project.</param>
/// <param name="Kind">Note, pinned finding or research question.</param>
/// <param name="Text">Text explicitly entered by the user.</param>
/// <param name="Resolved">Whether a question has an answer.</param>
internal sealed record NotebookEntry(Guid Id, NotebookKind Kind, string Text, bool Resolved)
{
    internal void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Text);
        if (!Enum.IsDefined(Kind) || Text.Length > MAX_LENGTH || Id == Guid.Empty
            || Resolved && Kind != NotebookKind.Question)
        {
            throw new ArgumentException("Check the entry type, length and resolution.");
        }
    }

    public string Label => Kind switch
    {
        NotebookKind.Finding => $"★ Finding · {Text}",
        NotebookKind.Question => Resolved ? $"Resolved · {Text}" : $"Open · {Text}",
        _ => $"Note · {Text}"
    };

    internal const int MAX_LENGTH = 4000;
}
