namespace SimpleAgent.Models.Documents;

/// <summary>A bounded excerpt with its opened document and physical line or page.</summary>
public sealed class EvidenceHit
{
    internal EvidenceHit(DocumentHandle handle, Attachment file, int number, string quote)
    {
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(quote);
        IsPage = file.Pdf is not null;
        Citation = $"{handle.Value}/{file.Name} · {(IsPage ? "page" : "line")} {number}";
        Quote = quote;
    }

    /// <summary>Gets the document handle, file name and one-based location.</summary>
    public string Citation { get; }
    /// <summary>Gets the excerpt with source casing and normalized whitespace.</summary>
    public string Quote { get; }
    internal bool IsPage { get; }
    internal string Passage => $"{Citation}\n{Quote}";
}
