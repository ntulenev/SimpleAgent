using System.Text;
using SimpleAgent.Abstractions;
using SimpleAgent.Storage;

namespace SimpleAgent.Tools;

/// <summary>Writes UTF-8 Markdown exclusively to the destination authorized on the command line.</summary>
/// <param name="destination">The preselected report file.</param>
internal sealed class MarkdownReportWriter(OutputFile destination) : IReportWriter
{
    /// <inheritdoc/>
    public string Write(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown) || Encoding.UTF8.GetByteCount(markdown) > MAX_BYTES)
        {
            throw new InvalidDataException("Supply nonempty Markdown of up to 32 KiB.");
        }

        byte[] content = Encoding.UTF8.GetBytes(markdown);
        try
        {
            destination.Write(stream => stream.Write(content));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"Unable to publish {destination.Name}. Choose a fresh writable file.", ex);
        }

        return $"Saved {destination.Name} · {content.Length} UTF-8 bytes";
    }

    private const int MAX_BYTES = 32 * 1024;
}
