namespace SimpleAgent.Storage;

/// <summary>Publishes a complete file at a fresh user-selected destination.</summary>
internal sealed class OutputFile
{
    internal OutputFile(string path, string extension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Choose an output file with the {extension} extension.");
        }

        FullPath = Path.GetFullPath(path);
        if (!Directory.Exists(Path.GetDirectoryName(FullPath)))
        {
            throw new DirectoryNotFoundException("The output directory does not exist.");
        }

        if (File.Exists(FullPath) || Directory.Exists(FullPath))
        {
            throw new IOException($"Choose a fresh output filename: {Name} already exists.");
        }
    }

    internal string FullPath { get; }
    internal string Name => Path.GetFileName(FullPath);

    internal void Write(Action<Stream> write)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(FullPath)!, Path.GetRandomFileName());
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                write(stream);
            }

            File.Move(temporary, FullPath);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }
}
