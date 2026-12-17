namespace SimpleAgent.Hosting;

/// <summary>Publishes task results through atomic file creation in the destination directory.</summary>
internal sealed class WorkResultExporter : IWorkResultExporter
{
    /// <inheritdoc/>
    public void Export(WorkItem item, string destination)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(destination);
        string result = item.FinalResult;
        string output = Path.GetFullPath(destination);
        if (!string.Equals(Path.GetExtension(output), ".md", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Choose a new Markdown file.");
        }
        string temporary = Path.Combine(Path.GetDirectoryName(output)!, Path.GetRandomFileName());
        using var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(result);
            }
            File.Move(temporary, output);
        }
        finally
        {
            stream.Dispose();
            File.Delete(temporary);
        }
    }

    internal static IWorkResultExporter Default { get; } = new WorkResultExporter();
}
