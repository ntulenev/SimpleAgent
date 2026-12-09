using SimpleAgent.Models.Documents;

namespace SimpleAgent.Abstractions;

/// <summary>Finds a small piece of evidence in a public static HTML page.</summary>
public interface IWebPageReader
{
    /// <summary>Creates an isolated browser session for one web-enabled run.</summary>
    IInteractiveWebSession? StartSession() => null;

    /// <summary>Reads a matching passage from a dated public archive capture.</summary>
    /// <param name="url">The original public HTTPS address.</param>
    /// <param name="period">The admitted capture dates.</param>
    /// <param name="find">The visible phrase to locate.</param>
    /// <param name="token">Cancels index lookup and replay.</param>
    Task<ArchivedPage> ReadArchivedPageAsync(Uri url, ArchivePeriod period, string find, CancellationToken token)
        => throw new NotSupportedException("Historical page reads are unavailable.");

    /// <summary>Reads the matching passage, table row or download link.</summary>
    /// <param name="url">The public HTTPS page.</param>
    /// <param name="find">The visible phrase or link text to locate.</param>
    /// <param name="token">Cancels the download and parsing.</param>
    Task<WebPageExcerpt> ReadPageAsync(Uri url, string find, CancellationToken token);
}
