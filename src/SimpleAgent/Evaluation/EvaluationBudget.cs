namespace SimpleAgent.Evaluation;

/// <summary>Enforces a shared request ceiling before any evaluation HTTP request reaches the provider.</summary>
internal sealed class EvaluationBudget : DelegatingHandler
{
    internal EvaluationBudget(int requests, HttpMessageHandler inner) : base(inner)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(requests);
        _remaining = requests;
    }

    /// <inheritdoc/>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Interlocked.Decrement(ref _remaining) < 0)
        {
            throw new InvalidOperationException("Evaluation request budget exhausted. Completed answers are on disk.");
        }

        return base.SendAsync(request, token);
    }

    private int _remaining;
}
