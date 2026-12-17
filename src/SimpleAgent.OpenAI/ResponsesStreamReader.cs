using System.Net.ServerSentEvents;
using System.Text.Json;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Reports progress and decodes the terminal event from a single SSE stream.</summary>
internal sealed class ResponsesStreamReader
{
    internal ResponsesStreamReader(IResponseProgress trace, IResponseDeserializer parser)
    {
        ArgumentNullException.ThrowIfNull(trace);
        ArgumentNullException.ThrowIfNull(parser);
        _trace = trace;
        _parser = parser;
    }

    internal async Task<ModelTurn> ReadStreamAsync(Stream stream, CancellationToken token)
    {
        var diagnostics = _trace as IResponseDiagnostics;
        var frames = diagnostics is null ? null : new Dictionary<string, int>();
        await foreach (var frame in SseParser.Create(stream).EnumerateAsync(token))
        {
            if (frame.Data == "[DONE]")
            {
                break;
            }

            using var document = JsonDocument.Parse(frame.Data);
            JsonElement data = document.RootElement;
            string kind = data.Required("type");
            if (frames is not null)
            {
                frames[kind] = frames.GetValueOrDefault(kind) + 1;
            }
            if (diagnostics is not null && frames is not null &&
                kind is "response.completed" or "response.incomplete" or "response.failed" or "error")
            {
                diagnostics.Trace("Stream events", string.Join("\n", frames.Select(pair =>
                    $"{pair.Key} × {pair.Value}")));
                data.TryGetProperty("response", out var terminal);
                diagnostics.Trace("Token usage", ResponseUsage.DescribeUsage(terminal));
            }
            switch (kind)
            {
                case "response.created":
                    _trace.Detail("Model", "Response opened");
                    break;
                case "response.web_search_call.in_progress":
                    _trace.Detail("Web search", "Started");
                    break;
                case "response.web_search_call.searching":
                    _trace.Detail("Web search", "Searching the web");
                    break;
                case "response.web_search_call.completed":
                    _trace.Detail("Web search", "Search completed");
                    break;
                case "response.output_item.done":
                    DescribeSearch(data.GetProperty("item"));
                    break;
                case "response.completed":
                case "response.incomplete":
                case "response.failed":
                case "error":
                    data.TryGetProperty("response", out var response);
                    try
                    {
                        if (kind == "response.completed")
                        {
                            return _parser.Parse(response);
                        }
                        if (kind == "response.incomplete")
                        {
                            var details = response.GetProperty("incomplete_details");
                            throw new InvalidDataException(
                                $"Incomplete model response ({details.Required("reason")}).");
                        }
                        throw new InvalidDataException("The API reported a failed response.");
                    }
                    catch (Exception error) when (response.ValueKind == JsonValueKind.Object)
                    {
                        ResponseUsage.Attach(error, response);
                        throw;
                    }
            }
        }

        throw new EndOfStreamException("The stream ended before a completed response arrived.");
    }

    private void DescribeSearch(JsonElement item)
    {
        if (item.Required("type") == "web_search_call" && item.TryGetProperty("action", out var action)
            && action.ValueKind == JsonValueKind.Object)
        {
            string kind = action.Required("type");
            string detail = kind switch
            {
                "search" when action.TryGetProperty("query", out var query) => query.ToString(),
                "search" when action.TryGetProperty("queries", out var queries) => queries.ToString(),
                _ => action.ToString()
            };
            _trace.Detail("Search action", $"{kind} · {detail}");
        }
    }

    private readonly IResponseProgress _trace;
    private readonly IResponseDeserializer _parser;
}
