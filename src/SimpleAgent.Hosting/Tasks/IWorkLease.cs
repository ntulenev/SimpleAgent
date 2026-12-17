namespace SimpleAgent.Hosting;

/// <summary>Excludes concurrent executors of a named task across processes.</summary>
internal interface IWorkLease
{
    /// <summary>Holds exclusive execution rights until disposed.</summary>
    /// <param name="name">Name of the task.</param>
    IDisposable Acquire(string name);
}
