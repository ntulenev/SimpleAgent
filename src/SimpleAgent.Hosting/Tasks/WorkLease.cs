using Microsoft.Extensions.Options;

namespace SimpleAgent.Hosting;

/// <summary>Excludes concurrent executors of a named task across processes.</summary>
internal sealed class WorkLease : IWorkLease
{
    /// <summary>Excludes concurrent executors of a named task across processes.</summary>
    /// <param name="options">Local task storage and limits.</param>
    public WorkLease(IOptions<WorkOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _root = options.Value.Root;
    }

    /// <inheritdoc/>
    public IDisposable Acquire(string name)
    {
        WorkItem.ValidateName(name);
        Directory.CreateDirectory(_root);
        try
        {
            return new FileStream(Path.Combine(_root, $"job-{name}.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException error)
        {
            throw new InvalidOperationException("Another executor holds this task.", error);
        }
    }

    private readonly string _root;
}
