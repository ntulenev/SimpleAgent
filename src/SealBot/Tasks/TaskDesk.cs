using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.OpenAI;
using SimpleAgent.Skills;

namespace SealBot;

/// <summary>Runs a single research worker for the lifetime of the app, independent of the task window.</summary>
internal sealed class TaskDesk : BackgroundService, IAsyncDisposable, IResponseProgress
{
    internal TaskDesk(ILibraryCatalog catalog, Func<Task<ISubscriptionProvider?>> provider)
        : this(catalog, AgentHost.DesktopTasks)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _provider = provider;
    }

    internal TaskDesk(ILibraryCatalog catalog, Func<IResponseProgress, IHost> create)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(create);
        _host = create(this);
        Model = new TasksViewModel(_host.Services.GetRequiredService<IWorkStore>(), catalog,
            _host.Services.GetRequiredService<IWorkResultExporter>(), ScheduleAsync);
    }

    internal IAttachmentLoader Attachments => _host.Services.GetRequiredService<IAttachmentLoader>();

    internal ISkillLoader Skills => _host.Services.GetRequiredService<ISkillLoader>();

    private async Task<WorkItem> ScheduleAsync(Func<IWorkEngine, Task<WorkItem>> action, CancellationToken token)
    {
        var subscription = _provider is null ? null : await _provider().WaitAsync(token);
        var ready = new TaskCompletionSource<WorkItem>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _queue.Writer.WriteAsync(async () =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                if (subscription is not null)
                {
                    using var host = AgentHost.DesktopTasks(this, subscription);
                    await host.StartAsync(token);
                    try
                    {
                        ready.TrySetResult(await action(host.Services.GetRequiredService<IWorkEngine>()));
                    }
                    finally
                    {
                        await host.StopAsync();
                    }
                    return;
                }
                if (!_started)
                {
                    await _host.StartAsync(token);
                    _started = true;
                }
                ready.TrySetResult(await action(_host.Services.GetRequiredService<IWorkEngine>()));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                ready.TrySetCanceled(token);
            }
            catch (Exception ex)
            {
                ready.TrySetException(ex);
            }
        }, token);
        return await ready.Task;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var execute in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            await execute();
        }
    }

    /// <inheritdoc/>
    public void Detail(string name, string detail)
    {
        // Only committed snapshots are displayed. Protocol content stays out of the chat transcript.
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        using (_host)
        {
            await Model.StopAsync();
            _queue.Writer.TryComplete();
            await StopAsync(CancellationToken.None);
            Dispose();
            if (_started)
            {
                await _host.StopAsync();
            }
        }
    }

    internal TasksViewModel Model { get; }
    private readonly Channel<Func<Task>> _queue = Channel.CreateBounded<Func<Task>>(1);
    private readonly IHost _host;
    private readonly Func<Task<ISubscriptionProvider?>>? _provider;
    private bool _started;
}
