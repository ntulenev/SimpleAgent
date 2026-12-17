using System.IO.Pipelines;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace SimpleAgent.Demo;

/// <summary>Serves bundled event streams at the HTTP boundary for the offline example.</summary>
internal sealed class ReplayHandler : HttpMessageHandler
{
    internal ReplayHandler(bool paceEvents)
    {
        _paceEvents = paceEvents;
    }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
        JsonElement body = payload.RootElement;
        string fixture = "search";
        if (body.TryGetProperty(PREVIOUS_RESPONSE_ID_KEY, out var previous))
        {
            JsonElement output = body.GetProperty(INPUT_KEY)[0];
            if (previous.GetString() != "demo_search" || output.GetProperty(CALL_ID_KEY).GetString() != "prints"
                || output.GetProperty(OUTPUT_KEY).GetString() != "24")
            {
                throw new InvalidDataException("The replay expected the calculated print count.");
            }

            fixture = "answer";
        }

        Stream stream = typeof(ReplayHandler).Assembly.GetManifestResourceStream($"SimpleAgent.Demo.{fixture}.sse")
            ?? throw new InvalidDataException("The bundled replay is missing.");
        if (_paceEvents)
        {
            var pipe = new Pipe();
            _ = PlayAsync(stream, pipe.Writer, token);
            stream = pipe.Reader.AsStream();
        }

        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("text/event-stream");
        return response;
    }

    private static async Task PlayAsync(Stream source, PipeWriter pipe, CancellationToken token)
    {
        Exception? error = null;
        try
        {
            using var reader = new StreamReader(source);
            await using var destination = pipe.AsStream(leaveOpen: true);
            await using var writer = new StreamWriter(destination);
            while (await reader.ReadLineAsync(token) is { } line)
            {
                await writer.WriteLineAsync(line.AsMemory(), token);
                if (line.Length == 0)
                {
                    await writer.FlushAsync(token);
                    await Task.Delay(_eventInterval, token);
                }
            }
        }
        catch (Exception ex)
        {
            error = ex;
        }
        finally
        {
            await pipe.CompleteAsync(error);
        }
    }

    private static readonly TimeSpan _eventInterval = TimeSpan.FromMilliseconds(350);
    private readonly bool _paceEvents;

    private const string CALL_ID_KEY = "call_id";
    private const string INPUT_KEY = "input";
    private const string OUTPUT_KEY = "output";
    private const string PREVIOUS_RESPONSE_ID_KEY = "previous_response_id";
}
