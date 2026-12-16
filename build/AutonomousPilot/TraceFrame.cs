namespace AutonomousPilot;

/// <summary>One Responses exchange without authorization, request headers or cookies.</summary>
/// <param name="Fingerprint">Digest of the exact request body, including all submitted tool results.</param>
/// <param name="MediaType">Content type required by the provider parser.</param>
/// <param name="Body">Original response bytes, including any tool calls.</param>
internal sealed record TraceFrame(string Fingerprint, string MediaType, byte[] Body)
{
    public int Status { get; init; } = (int)System.Net.HttpStatusCode.OK;
    public int? DelaySeconds { get; init; }
    public bool RetryEnabled { get; init; }

    internal const int TRANSPORT_FAILURE = 0;
}
