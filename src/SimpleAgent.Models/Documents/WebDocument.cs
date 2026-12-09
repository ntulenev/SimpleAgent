namespace SimpleAgent.Models.Documents;

/// <summary>A parsed document and the address that supplied its contents.</summary>
public sealed class WebDocument
{
    /// <summary>Associates a downloaded snapshot with its final public HTTPS URL.</summary>
    /// <param name="source">The address that supplied the file.</param>
    /// <param name="file">The parsed PDF or spreadsheet snapshot.</param>
    public WebDocument(Uri source, Attachment file)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(file);
        if (!source.IsAbsoluteUri || source.Scheme != Uri.UriSchemeHttps || source.UserInfo.Length != 0 ||
            (file.Pdf is null && file.Sheets.IsEmpty))
        {
            throw new ArgumentException("Expected a PDF or spreadsheet from an HTTPS document URL.");
        }

        Source = source;
        File = file;
    }

    /// <summary>Gets the final HTTPS address after redirects.</summary>
    public Uri Source { get; }
    /// <summary>Gets the locally parsed file.</summary>
    public Attachment File { get; }
}
