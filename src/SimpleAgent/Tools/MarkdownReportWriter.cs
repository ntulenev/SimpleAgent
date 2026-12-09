using System.Text;
using SimpleAgent.Abstractions;
using SimpleAgent.Storage;

namespace SimpleAgent.Tools;

/// <summary>Writes UTF-8 Markdown exclusively to the destination authorized on the command line.</summary>
internal sealed class MarkdownReportWriter : IReportWriter
{
    internal MarkdownReportWriter(OutputFile destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        _destination = destination;
    }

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
            _destination.Write(stream => stream.Write(content));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"Unable to publish {_destination.Name}. Choose a fresh writable file.", ex);
        }

        return $"Saved {_destination.Name} · {content.Length} UTF-8 bytes";
    }

    private const int MAX_BYTES = 32 * 1024;
    private readonly OutputFile _destination;
}
