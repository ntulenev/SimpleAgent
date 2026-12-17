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
        : this(store, engine, logger, clock, ResolveDispatcher(store), null)
    {
    }

    internal ScheduleWorker(IWorkStore store, IWorkEngine engine, ILogger<ScheduleWorker> logger,
        TimeProvider clock, IWorkDispatcher dispatcher, IScheduleObserver? observer)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _logger = logger;
        _store = store;
        _engine = engine;
        _clock = clock;
        _dispatcher = dispatcher;
        _observer = observer;
    }

    private static IWorkDispatcher ResolveDispatcher(IWorkStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        return (store as IWorkDispatchSource)?.Dispatcher
            ?? throw new ArgumentException("The store has no dispatch queue.", nameof(store));
    }

    private void Notify(Action<IScheduleObserver> send)
    {
        if (_observer is null)
        {
            return;
        }

        try
        {
            send(_observer);
        }
        catch (Exception error)
        {
            // Notification failures must never change execution or accounting.
            _logger.LogWarning("Worker notification failed with {Category}", error.GetType().Name);
        }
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
                Notify(observer => observer.Failed(ex.GetType().Name));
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
        var job = target is null ? null : _dispatcher.Take(now, target);
        if (job is null)
        {
            return false;
        }
        try
        {
            Notify(observer => observer.Started(job.Name, job.ScheduledBy));
            await _engine.ContinueAsync(job.Name, false, item =>
            {
                if (item.Approval is { Granted: null })
                {
                    Notify(observer => observer.ApprovalRequired(job.Name));
                }
            }, token);
        }
        finally
        {
            var result = _store.Get(job.Name);
            _dispatcher.Settle(result);
            Notify(observer => observer.Finished(job.Name, result.State, result.Requests));
        }
        return true;
    }

    private static readonly TimeSpan _poll = TimeSpan.FromSeconds(15);
    private readonly ILogger<ScheduleWorker> _logger;
    private readonly IWorkDispatcher _dispatcher;
    private readonly IWorkStore _store;
    private readonly IWorkEngine _engine;
    private readonly IScheduleObserver? _observer;
    private readonly TimeProvider _clock;
}
