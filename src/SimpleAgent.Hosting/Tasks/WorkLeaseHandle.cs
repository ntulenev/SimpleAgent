namespace SimpleAgent.Hosting;

/// <summary>Holds the legacy compatibility lock together with one case-sensitive task lock.</summary>
internal sealed class WorkLeaseHandle : IDisposable
{
    internal WorkLeaseHandle(FileStream legacy, FileStream exact)
    {
        ArgumentNullException.ThrowIfNull(legacy);
        ArgumentNullException.ThrowIfNull(exact);
        _legacy = legacy;
        _exact = exact;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        using (_legacy)
        {
            _exact.Dispose();
        }
    }

    private readonly FileStream _legacy;
    private readonly FileStream _exact;
}
