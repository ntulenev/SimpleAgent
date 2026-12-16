namespace AutonomousPilot;

/// <summary>Counts requests at the transport, including concurrent calls and unsuccessful sends.</summary>
internal sealed class Meter : DelegatingHandler
{
    internal Meter(bool live, int ceiling, TraceTransport? trace = null)
        : base((HttpMessageHandler?)trace ?? (live ? new HttpClientHandler { AllowAutoRedirect = false }
            : new Offline()))
    {
        _ceiling = ceiling;
        Trace = trace;
    }

    internal TraceTransport? Trace { get; }

    /// <inheritdoc/>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.Method != HttpMethod.Post || request.RequestUri != Endpoint
            || Interlocked.Increment(ref _reserved) > _ceiling)
        {
            throw new InvalidOperationException("Request outside the pilot allowance.");
        }
        Interlocked.Increment(ref _calls);
        if (Interlocked.Increment(ref _active) > 1)
        {
            Overlap = true;
        }
        try
        {
            var result = await base.SendAsync(request, token);
            if (!result.IsSuccessStatusCode)
            {
                Fatal |= result.StatusCode is System.Net.HttpStatusCode.Unauthorized
                    or System.Net.HttpStatusCode.Forbidden
                    or System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.PaymentRequired;
            }
            return result;
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }

    internal int Calls => _calls;
    internal bool Fatal { get; private set; }
    internal bool Overlap { get; private set; }
    internal const int CEILING = 120;
    internal static readonly Uri Endpoint = new("https://api.openai.com/v1/responses");
    private readonly int _ceiling;
    private static int _reserved;
    private int _calls;
    private int _active;
}
