using SimpleAgent.Hosting;

namespace SealBot.Tests;

internal sealed class WaitingWorker : IWorkEngine
{
    public Task<WorkItem> CreateAsync(string name, string goal, WorkSetup setup, Action<WorkItem>? progress,
        CancellationToken token) => StartAsync(name, goal, setup.Files, setup.Web, setup.PlanOnly, progress, token);

    public async Task<WorkItem> StartAsync(string name, string goal, string[] files, bool web, bool planOnly,
        Action<WorkItem>? progress, CancellationToken token)
    {
        Started.SetResult();
        try
        {
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException();
        }
        finally
        {
            Cancelled = token.IsCancellationRequested;
        }
    }

    public Task<WorkItem> ContinueAsync(string name, bool retry, Action<WorkItem>? progress, CancellationToken token) =>
        throw new NotSupportedException();

    public Task<WorkItem> ReplanAsync(string name, Action<WorkItem>? progress, CancellationToken token) =>
        throw new NotSupportedException();

    internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal bool Cancelled { get; private set; }
}
