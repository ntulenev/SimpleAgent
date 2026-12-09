namespace SimpleAgent.Models.Turns;

/// <summary>A source citation attached to a model response.</summary>
public sealed record SourceCitation
{
    /// <summary>Associates a source's title with its original URL.</summary>
    /// <param name="title">The source label supplied by the provider.</param>
    /// <param name="url">The cited URL as supplied by the provider.</param>
    public SourceCitation(string title, string url)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        Title = title;
        Url = url;
    }

    /// <summary>Gets the display title.</summary>
    public string Title { get; }
    /// <summary>Gets the source URL.</summary>
    public string Url { get; }
}
