using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Tracks the active conversation operation through completion, cancellation and window shutdown.</summary>
internal sealed class ConversationOperation
{
    internal ConversationOperation(ConversationState state, TranscriptViewModel transcript,
        SubscriptionState subscription, Func<bool> reset, Action loadServers, Action finished)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(transcript);
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(reset);
        ArgumentNullException.ThrowIfNull(loadServers);
        ArgumentNullException.ThrowIfNull(finished);
        _state = state;
        _transcript = transcript;
        _subscription = subscription;
        _reset = reset;
        _loadServers = loadServers;
        _finished = finished;
    }

    internal async Task StopAsync()
    {
        if (_running is { } running)
        {
            try
            {
                _state.Cancel();
            }
            finally
            {
                // A cancellation callback may throw after signalling the active request.
                await running.Task;
            }
        }
    }

    internal async Task RunAsync(Func<CancellationToken, Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _running = completion;
        var operation = _state.Begin();
        _transcript.Begin();
        try
        {
            await action(operation);
            _transcript.Detail("Execution completed", null, "Operation finished.");
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            _transcript.Detail("Execution cancelled", null, "Cancellation observed by the active operation.");
            _transcript.Message("SealBot", "Run stopped.");
        }
        catch (Exception ex) when (ex.GetBaseException() is AccountChangedException)
        {
            if (_reset())
            {
                _subscription.InvalidateAccount();
            }
            _transcript.Message("SealBot", ex.GetBaseException().Message, MessageKind.Error);
        }
        catch (Exception ex)
        {
            var reason = ex.GetBaseException().Message;
            _transcript.Detail("Execution failed", null, $"{ex.GetType().Name}: {reason}");
            _transcript.Message("SealBot", reason, MessageKind.Error, connecting: _state.Connecting);
        }
        finally
        {
            if (_state.Connecting)
            {
                _loadServers();
            }
            _running = null;
            _state.Complete();
            completion.TrySetResult();
            _finished();
        }
    }

    private readonly ConversationState _state;
    private readonly TranscriptViewModel _transcript;
    private readonly SubscriptionState _subscription;
    private readonly Func<bool> _reset;
    private readonly Action _loadServers;
    private readonly Action _finished;
    private TaskCompletionSource? _running;
}
