using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace SimpleAgent.Hosting;

/// <summary>Claims due research plans from the persistent queue while the desktop client is closed.</summary>
public sealed class ScheduleWorker : BackgroundService
{
    /// <summary>Connects the host worker to the same task storage and execution engine as SealBot.</summary>
    /// <param name="store">Local queue and task checkpoints.</param>
    /// <param name="engine">Configured research engine.</param>
    /// <param name="logger">Worker diagnostics without task contents.</param>
    /// <param name="clock">UTC dispatch clock.</param>
    public ScheduleWorker(IWorkStore store, IWorkEngine engine, ILogger<ScheduleWorker> logger, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
        _store = store;
        _engine = engine;
        _clock = clock;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await DispatchAsync(stoppingToken))
                {
                    continue;
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogWarning("Scheduled run stopped with {Category}", ex.GetType().Name);
                Console.Error.WriteLine($"Worker stopped an attempt · {ex.GetType().Name}");
            }
            await Task.Delay(_poll, _clock, stoppingToken);
        }
    }

    internal async Task<bool> DispatchAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var now = _clock.GetUtcNow();
        var target = await _engine.ScheduleTargetAsync(now, token);
        token.ThrowIfCancellationRequested();
        var job = target is null ? null : _store.Take(now, target);
        if (job is null)
        {
            return false;
        }
        Console.WriteLine($"Started {job.Name} · template {job.ScheduledBy}");
        try
        {
            await _engine.ContinueAsync(job.Name, false, item =>
            {
                if (item.Approval is { Granted: null })
                {
                    Console.WriteLine($"Approval required · task show {job.Name}");
                }
            }, token);
        }
        finally
        {
            var result = _store.Get(job.Name);
            _store.Settle(result);
            Console.WriteLine($"{job.Name} · {result.State} · {result.Requests} requests");
        }
        return true;
    }

    private static readonly TimeSpan _poll = TimeSpan.FromSeconds(15);
    private readonly ILogger<ScheduleWorker> _logger;
    private readonly IWorkStore _store;
    private readonly IWorkEngine _engine;
    private readonly TimeProvider _clock;
}
