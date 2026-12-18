using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.CircuitBreaker;

namespace SimpleAgent.Hosting;

/// <summary>Temporarily pauses model requests during an outage without replaying a billable POST.</summary>
internal sealed class ModelCircuitHandler : DelegatingHandler
{
    internal ModelCircuitHandler(HttpMessageHandler transport)
    {
        ArgumentNullException.ThrowIfNull(transport);
        var pipeline = new ResiliencePipelineBuilder<HttpResponseMessage>()
            .AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
            {
                MinimumThroughput = SAMPLE_SIZE,
                SamplingDuration = TimeSpan.FromSeconds(WINDOW_SECONDS),
                FailureRatio = FAILURE_RATIO,
                BreakDuration = TimeSpan.FromSeconds(PAUSE_SECONDS)
            }).Build();
        InnerHandler = new ResilienceHandler(pipeline) { InnerHandler = transport };
    }

    /// <inheritdoc/>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            return await base.SendAsync(request, token);
        }
        catch (BrokenCircuitException)
        {
            throw new HttpRequestException("Model service temporarily paused after repeated transient failures.");
        }
    }

    private const int SAMPLE_SIZE = 5;
    private const int WINDOW_SECONDS = 30;
    private const double FAILURE_RATIO = 0.8;
    private const int PAUSE_SECONDS = 15;
}
