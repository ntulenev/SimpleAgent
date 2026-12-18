using System.Collections.Immutable;
using System.IO;

namespace SealBot;

/// <summary>Enumerates a bounded local folder without traversing hidden subtrees or links.</summary>
internal static class LibraryFiles
{
    internal static ImmutableArray<string> Discover(IEnumerable<string> files, string? folder, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in files)
        {
            ValidatePath(path);
            if (!Supported(path))
            {
                throw new ArgumentException("Choose TXT, Markdown, PDF or DOCX files.");
            }
            Add(path);
        }
        if (folder is not null)
        {
            ValidatePath(folder);
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = false,
                IgnoreInaccessible = false,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System
            };
            var pending = new Stack<DirectoryInfo>();
            pending.Push(new DirectoryInfo(folder));
            while (pending.TryPop(out var directory))
            {
                token.ThrowIfCancellationRequested();
                ValidatePath(directory.FullName);
                foreach (var item in directory.EnumerateFileSystemInfos("*", options))
                {
                    token.ThrowIfCancellationRequested();
                    if (item.Name.StartsWith(DOT))
                    {
                        continue;
                    }
                    if (item is DirectoryInfo child)
                    {
                        pending.Push(child);
                    }
                    else if (Supported(item.Name))
                    {
                        Add(item.FullName);
                    }
                }
            }
        }
        return [.. paths.Order(StringComparer.OrdinalIgnoreCase)];

        void Add(string path)
        {
            token.ThrowIfCancellationRequested();
            if (paths.Add(path) && paths.Count > MAX_FILES)
            {
                throw new InvalidOperationException($"Choose at most {MAX_FILES} documents.");
            }
        }
    }

    internal static void ValidatePath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || new Uri(path).IsUnc || Path.GetFullPath(path) != path)
        {
            throw new ArgumentException("Choose a local absolute path.");
        }
        for (string? item = path; item is not null; item = Path.GetDirectoryName(item))
        {
            if (File.GetAttributes(item).HasFlag(FileAttributes.ReparsePoint))
            {
                throw new ArgumentException("Choose regular documents and folders instead of links.");
            }
        }
    }

    internal static bool Supported(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".txt" or ".md" or ".pdf" or ".docx";

    internal const int MAX_FILES = 2_048;
    private const char DOT = '.';
}
