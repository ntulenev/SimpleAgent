using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Tasks;

namespace SimpleAgent.Hosting;

/// <summary>A bounded observation from a successful tool or a provider citation.</summary>
/// <param name="Id">Stable reference within this task.</param>
/// <param name="Tool">Observed operation.</param>
/// <param name="Origin">Document, citation or operation label.</param>
/// <param name="Excerpt">Literal tool output or provider title.</param>
/// <param name="Detail">Executed equation or bounded arguments for inspection.</param>
/// <param name="Document">Whether the operation read a selected document.</param>
public sealed record WorkSource(string Id, string Tool, string Origin, string Excerpt, string Detail,
    bool Document = false)
{
    /// <summary>Gets the serialized source reference.</summary>
    public string Id
    {
        get => Key.Value;
        init => Key = new SourceId(value);
    }

    internal SourceId Key { get; private init; } = new SourceId(Id);

    /// <summary>Gets exact input names reported by the reader, independent of display labels.</summary>
    public System.Collections.Immutable.ImmutableArray<string>? Documents { get; init; }

    /// <summary>Gets whether the evidence limit omitted the end of the observation.</summary>
    public bool Truncated { get; init; }

    /// <summary>Gets whether the reader verified a unique current signed page label.</summary>
    public bool CurrentSignedPage { get; init; }

    /// <summary>Gets complete worksheet cells within the retained observation.</summary>
    public System.Collections.Immutable.ImmutableArray<string> Cells { get; init; } = [];

    internal bool SupportsQuote(string quote) => !string.IsNullOrWhiteSpace(quote)
        && (Tool switch
        {
            ToolNames.CALCULATOR => Excerpt == quote,
            ToolNames.TABLE_READ or ToolNames.PDF_READ_PAGE =>
                DocumentRecords.Complete(Tool, Excerpt, Cells, Truncated).Contains(quote, StringComparer.Ordinal),
            _ => Excerpt.Contains(quote, StringComparison.Ordinal)
        });

    internal bool Covers(string name) => Document && (Documents is null
        ? string.Equals(Origin, name, StringComparison.OrdinalIgnoreCase)
        : Documents.Value.Contains(name, StringComparer.OrdinalIgnoreCase));
}
