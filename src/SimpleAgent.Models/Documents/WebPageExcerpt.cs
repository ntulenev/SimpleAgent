using SimpleAgent.Models.Turns;

namespace SimpleAgent.Models.Documents;

/// <summary>A bounded HTML excerpt and the address that supplied it.</summary>
public sealed class WebPageExcerpt
{
    /// <summary>Creates a traceable piece of static page evidence.</summary>
    /// <param name="source">The page title and final URL.</param>
    /// <param name="text">The heading, matched text and any associated links.</param>
    public WebPageExcerpt(SourceCitation source, string text)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (text.Length > MAX_CHARACTERS)
        {
            throw new InvalidDataException("Page excerpt exceeds the character limit.");
        }

        Source = source;
        Text = text;
    }

    /// <summary>Gets the page that supplied the excerpt.</summary>
    public SourceCitation Source { get; }
    /// <summary>Gets the excerpt returned to the model.</summary>
    public string Text { get; }
    /// <summary>Maximum characters returned for one page read.</summary>
    public const int MAX_CHARACTERS = 2048;
}
