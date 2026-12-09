namespace SimpleAgent.Models.Documents;

/// <summary>A bounded page excerpt with its original URL and confirmed UTC capture time.</summary>
public sealed class ArchivedPage
{
    /// <summary>Records a dated excerpt after the archive replay has confirmed the capture.</summary>
    /// <param name="original">The original public HTTPS page.</param>
    /// <param name="captured">The verified archive instant.</param>
    /// <param name="page">The passage with a citation to its archived copy.</param>
    public ArchivedPage(Uri original, DateTimeOffset captured, WebPageExcerpt page)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(page);
        Original = original;
        Captured = captured.ToUniversalTime();
        Page = page;
    }

    /// <summary>Gets the original page address.</summary>
    public Uri Original { get; }
    /// <summary>Gets the instant confirmed by the replay service.</summary>
    public DateTimeOffset Captured { get; }
    /// <summary>Gets the archived evidence and replay citation.</summary>
    public WebPageExcerpt Page { get; }
}
