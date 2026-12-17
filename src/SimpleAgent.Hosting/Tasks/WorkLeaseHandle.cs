namespace SimpleAgent.Hosting;

/// <summary>Holds the legacy compatibility lock together with one case-sensitive task lock.</summary>
/// <param name="legacy">Shared handle excluding older executors.</param>
/// <param name="exact">Exclusive handle for the exact SQLite key.</param>
internal sealed class WorkLeaseHandle(FileStream legacy, FileStream exact) : IDisposable
{
    /// <inheritdoc/>
    public void Dispose()
    {
        using (legacy)
        {
            exact.Dispose();
        }
    }
}
