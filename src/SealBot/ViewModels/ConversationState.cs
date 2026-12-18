using System.ComponentModel;

namespace SealBot;

/// <summary>Owns the draft files, active operation and single pending clarification of a conversation.</summary>
internal sealed class ConversationState : INotifyPropertyChanged
{
    internal void Attach(IEnumerable<string> paths) =>
        _paths.AddRange(paths.Except(_paths, StringComparer.OrdinalIgnoreCase));

    internal void Remove(string path) => _paths.Remove(path);

    internal void ClearFiles() => _paths.Clear();

    internal void PrepareConnection() => Connecting = true;

    internal CancellationToken Begin()
    {
        if (Busy)
        {
            throw new InvalidOperationException("Another operation is already in progress.");
        }

        _operation = new CancellationTokenSource();
        Notify();
        return _operation.Token;
    }

    internal void RequestReply(TaskCompletionSource<string> reply)
    {
        if (!Busy || Stopping || _reply is not null)
        {
            throw new InvalidOperationException("A clarification requires one active request.");
        }

        _reply = reply;
        Notify();
    }

    internal bool TryReply(string text)
    {
        if (_reply is null || Stopping || string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var pending = _reply;
        _reply = null;
        Notify();
        return pending.TrySetResult(text);
    }

    internal void Cancel()
    {
        _operation?.Cancel();
        Notify();
    }

    internal void Complete()
    {
        _reply = null;
        _operation?.Dispose();
        _operation = null;
        Connecting = false;
        Notify();
    }

    private void Notify() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

    public event PropertyChangedEventHandler? PropertyChanged;
    public string Status => Stopping ? "Stopping…" : Waiting ? "Waiting for your reply" :
        Connecting ? "Connecting to MCP…" : Busy ? "SealBot is thinking…" : "Ready";
    public string Placeholder => Waiting ? "Type your reply…" : Busy ? "Request in progress…" : "Message SealBot…";
    internal bool Busy => _operation is not null;
    internal bool Stopping => _operation?.IsCancellationRequested == true;
    internal bool Waiting => _reply is not null && !Stopping;
    internal bool Connecting { get; private set; }
    internal IReadOnlyList<string> Paths => [.. _paths];

    private readonly List<string> _paths = [];
    private TaskCompletionSource<string>? _reply;
    private CancellationTokenSource? _operation;
}
