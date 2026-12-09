using System.Globalization;

namespace SimpleAgent.Models.Documents;

/// <summary>Describes a named file inside the selected ZIP archive.</summary>
public sealed class ArchiveMember
{
    /// <summary>Validates an archive-relative file name and its declared uncompressed length.</summary>
    /// <param name="path">The exact archive path, using forward slashes.</param>
    /// <param name="length">The number of uncompressed bytes.</param>
    public ArchiveMember(string path, long length)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > MAX_PATH_LENGTH || path.Contains(BACKSLASH) ||
            path.Contains(DRIVE_SEPARATOR) || path.Split(SEPARATOR).Any(part => part is "" or "." or "..") ||
            path.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format))
        {
            throw new InvalidDataException("Expected a short relative ZIP member path.");
        }

        if (length < 0 || length > ArchiveBundle.MAX_EXPANDED_BYTES)
        {
            throw new InvalidDataException("ZIP member exceeds the expanded size allowance.");
        }

        Path = path;
        Length = length;
    }

    /// <summary>Gets the exact case-sensitive path shown in the archive index.</summary>
    public string Path { get; }
    /// <summary>Gets the declared uncompressed size in bytes.</summary>
    public long Length { get; }
    /// <summary>Gets the lowercase extension used to select the local decoder.</summary>
    public string Extension => System.IO.Path.GetExtension(Path).ToLowerInvariant();
    /// <summary>Gets whether the agent can open this file as text, a PDF or a spreadsheet.</summary>
    public bool CanOpen => Extension is ".txt" or ".md" or ".json" or ".pdf" or ".csv" or ".xlsx";

    /// <summary>The archive directory separator.</summary>
    public const char SEPARATOR = '/';
    private const char BACKSLASH = '\\';
    private const char DRIVE_SEPARATOR = ':';
    private const int MAX_PATH_LENGTH = 160;
}
