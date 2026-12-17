namespace SimpleAgent.Tests;

internal sealed class PendingLineReader : TextReader
{
    public override async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        Token = cancellationToken;
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return null;
        }
        finally
        {
            Finished = true;
        }
    }

    internal CancellationToken Token { get; private set; }
    internal bool Finished { get; private set; }
}
