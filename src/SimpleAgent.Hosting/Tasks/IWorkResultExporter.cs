namespace SimpleAgent.Hosting;

/// <summary>Publishes the final result of a completed task.</summary>
public interface IWorkResultExporter
{
    /// <summary>Creates a new Markdown file without overwriting an existing file.</summary>
    /// <param name="item">The completed task selected for publication.</param>
    /// <param name="destination">The new file path chosen by the user.</param>
    void Export(WorkItem item, string destination);
}
