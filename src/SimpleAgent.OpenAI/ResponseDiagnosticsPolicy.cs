using System.ClientModel.Primitives;
using System.Net;

namespace SimpleAgent.OpenAI;

/// <summary>Reports SDK response headers without collecting request bodies or authentication data.</summary>
internal sealed class ResponseDiagnosticsPolicy : PipelinePolicy
{
    internal ResponseDiagnosticsPolicy(IResponseProgress trace)
    {
        ArgumentNullException.ThrowIfNull(trace);
        _diagnostics = trace as IResponseDiagnostics;
    }

    /// <inheritdoc/>
    public override void Process(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int index)
    {
        ArgumentNullException.ThrowIfNull(message);
        ProcessNext(message, pipeline, index);
        Observe(message.Response);
    }

    /// <inheritdoc/>
    public override async ValueTask ProcessAsync(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline,
        int index)
    {
        ArgumentNullException.ThrowIfNull(message);
        await ProcessNextAsync(message, pipeline, index);
        Observe(message.Response);
    }

    private void Observe(PipelineResponse? response)
    {
        if (_diagnostics is not null && response is not null)
        {
            var id = response.Headers.TryGetValue("x-request-id", out var value) ? value : "unreported";
            _diagnostics.Trace("HTTP response", $"{response.Status} {(HttpStatusCode)response.Status} · {id}");
        }
    }

    private readonly IResponseDiagnostics? _diagnostics;
}
