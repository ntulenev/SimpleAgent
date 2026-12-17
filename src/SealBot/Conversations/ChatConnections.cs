using System.IO;
using SimpleAgent.Mcp;

namespace SealBot;

/// <summary>Owns the active MCP session across serialized desktop connection changes.</summary>
internal sealed class ChatConnections : IAsyncDisposable
{
    internal ChatConnections(IChatFeedback feedback, Func<string, CancellationToken, Task<IMcpSession>> connect)
    {
        ArgumentNullException.ThrowIfNull(feedback);
        ArgumentNullException.ThrowIfNull(connect);
        _feedback = feedback;
        _connect = connect;
    }

    internal IMcpSession? Current { get; private set; }

    internal async Task ConnectAsync(string path, CancellationToken token)
    {
        _feedback.Report("MCP discovery", null, $"Opening configuration {Path.GetFileName(path)}");
        var next = await _connect(path, token);
        if (token.IsCancellationRequested)
        {
            await CloseInactiveAsync(next, "Could not close the cancelled MCP connection.");
            token.ThrowIfCancellationRequested();
        }

        var previous = Current;
        Current = next;
        try
        {
            foreach (var (name, tools) in next.ServerTools)
            {
                ReportConnection("MCP connected", null,
                    $"{name} · {tools.Length} permitted tools\n{string.Join(", ", tools)}");
            }
        }
        finally
        {
            if (previous is not null)
            {
                await CloseInactiveAsync(previous, "Could not close the previous MCP connection.");
            }
        }
    }

    private async Task CloseInactiveAsync(IMcpSession session, string warning)
    {
        try
        {
            await session.DisposeAsync();
        }
        catch (Exception error)
        {
            ReportConnection("MCP cleanup warning", warning, $"{warning} ({error.GetType().Name})");
        }
    }

    private void ReportConnection(string label, string? summary, string description)
    {
        try
        {
            _feedback.Report(label, summary, description);
        }
        catch (Exception error)
        {
            // A notification failure cannot change the outcome of an already committed connection.
            System.Diagnostics.Trace.TraceWarning("Could not display {0} ({1}).", label, error.GetType().Name);
        }
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        var current = Current;
        Current = null;
        return current?.DisposeAsync() ?? ValueTask.CompletedTask;
    }

    private readonly IChatFeedback _feedback;
    private readonly Func<string, CancellationToken, Task<IMcpSession>> _connect;
}
