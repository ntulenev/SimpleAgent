using System.Net;
using System.Net.ServerSentEvents;
using System.Text.Json;

namespace AutonomousPilot;

/// <summary>Retries one explicit overload refusal, through the same HTTP budget, before any output.</summary>
internal sealed class OverloadRetry : DelegatingHandler
{
    internal OverloadRetry(HttpMessageHandler budget, bool playback = false) : base(budget) => _playback = playback;

    /// <inheritdoc/>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (request.Content is null)
        {
            return await base.SendAsync(request, token);
        }
        byte[] body = await request.Content.ReadAsByteArrayAsync(token);
        var response = await base.SendAsync(request, token);
        TimeSpan? wait;
        try
        {
            wait = await BackoffAsync(response, token);
        }
        catch
        {
            response.Dispose();
            throw;
        }
        if (wait is not { } delay || delay < TimeSpan.Zero || delay > _maximum)
        {
            return response;
        }
        response.Dispose();
        if (!_playback)
        {
            await Task.Delay(delay, token);
        }
        token.ThrowIfCancellationRequested();
        using var repeat = new HttpRequestMessage(request.Method, request.RequestUri)
        {
            Content = new ByteArrayContent(body),
            Version = request.Version,
            VersionPolicy = request.VersionPolicy
        };
        foreach (var header in request.Headers)
        {
            repeat.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
        foreach (var header in request.Content.Headers)
        {
            repeat.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
        return await base.SendAsync(repeat, token);
    }

    private static async Task<TimeSpan?> BackoffAsync(HttpResponseMessage response, CancellationToken token)
    {
        if (response.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests)
        {
            var retry = response.Headers.RetryAfter;
            return retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow);
        }
        if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentType?.MediaType != STREAM)
        {
            return null;
        }
        var bytes = await response.Content.ReadAsByteArrayAsync(token);
        using var stream = new MemoryStream(bytes, writable: false);
        try
        {
            await foreach (var frame in SseParser.Create(stream).EnumerateAsync(token))
            {
                using var item = JsonDocument.Parse(frame.Data);
                var root = item.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(TYPE, out var type)
                    || type.ValueKind != JsonValueKind.String)
                {
                    return null;
                }
                if (type.GetString() is "response.created" or "response.in_progress")
                {
                    continue;
                }
                if (!type.ValueEquals(ERROR) || !root.TryGetProperty(ERROR, out var error)
                    || error.ValueKind != JsonValueKind.Object || !error.TryGetProperty("code", out var code)
                    || code.ValueKind != JsonValueKind.String || !code.ValueEquals(OVERLOAD))
                {
                    return null;
                }
                if (error.TryGetProperty("headers", out var headers) && headers.ValueKind == JsonValueKind.Object
                    && headers.TryGetProperty("retry-after", out var seconds))
                {
                    return int.TryParse(seconds.ToString(), out int count) ? TimeSpan.FromSeconds(count) : null;
                }
                return _defaultDelay;
            }
        }
        catch (JsonException)
        {
            // The provider parser reports malformed frames. Never repeat an ambiguous stream.
        }
        return null;
    }

    private const string STREAM = "text/event-stream";
    private const string TYPE = "type";
    private const string ERROR = "error";
    private const string OVERLOAD = "server_is_overloaded";
    private static readonly TimeSpan _maximum = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _defaultDelay = TimeSpan.FromSeconds(5);
    private readonly bool _playback;
}
