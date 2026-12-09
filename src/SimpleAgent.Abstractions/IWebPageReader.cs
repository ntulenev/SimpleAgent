using SimpleAgent.Models.Documents;

namespace SimpleAgent.Abstractions;

/// <summary>Finds a small piece of evidence in a public static HTML page.</summary>
public interface IWebPageReader
{
    /// <summary>Creates an isolated browser session for one web-enabled run.</summary>
    IInteractiveWebSession? StartSession() => null;

    /// <summary>Reads the matching passage, table row or download link.</summary>
    /// <param name="url">The public HTTPS page.</param>
    /// <param name="find">The visible phrase or link text to locate.</param>
    /// <param name="token">Cancels the download and parsing.</param>
    Task<WebPageExcerpt> ReadPageAsync(Uri url, string find, CancellationToken token);
}
