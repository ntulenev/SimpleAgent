using SimpleAgent.Models.Documents;

namespace SimpleAgent.Abstractions;

/// <summary>Recognizes printed English in one bounded portion of a local attachment.</summary>
public interface IOcrReader
{
    /// <summary>Returns a labeled excerpt with one recognized text line per row.</summary>
    /// <param name="source">The validated attachment snapshot.</param>
    /// <param name="page">The one-based physical page, or one for a picture.</param>
    /// <param name="region">The optional crop in upright image coordinates.</param>
    /// <param name="token">The task cancellation token.</param>
    string Read(OcrSource source, int page, OcrRegion? region, CancellationToken token);
}
