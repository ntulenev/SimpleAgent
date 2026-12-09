using SimpleAgent.Models.Documents;

namespace SimpleAgent.Abstractions;

/// <summary>Fetches a public document into a locally parsed snapshot.</summary>
public interface IWebDocumentReader
{
    /// <summary>Downloads and parses a supported document within its attachment limits.</summary>
    /// <param name="url">The requested public HTTPS address.</param>
    /// <param name="token">Cancels the download and parsing.</param>
    Task<WebDocument> ReadAsync(Uri url, CancellationToken token);
}
