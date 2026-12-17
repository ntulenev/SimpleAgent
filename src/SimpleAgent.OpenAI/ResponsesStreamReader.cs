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
            if (!UniqueFields(data))
            {
                var error = new InvalidDataException("Ambiguous fields in the response stream.");
                if (data.ValueKind == JsonValueKind.Object
                    && data.EnumerateObject().Count(field => field.NameEquals(JsonFields.RESPONSE)) == 1
                    && data.GetProperty(JsonFields.RESPONSE) is { ValueKind: JsonValueKind.Object } responseBody)
                {
                    ResponseUsage.Attach(error, responseBody);
                }
                throw error;
            }
            string kind = data.Required(JsonFields.TYPE);
            if (frames is not null)
            {
                frames[kind] = frames.GetValueOrDefault(kind) + 1;
            }
            if (diagnostics is not null && frames is not null &&
                kind is "response.completed" or "response.incomplete" or "response.failed" or "error")
            {
                diagnostics.Trace("Stream events", string.Join("\n", frames.Select(pair =>
                    $"{pair.Key} × {pair.Value}")));
                data.TryGetProperty(JsonFields.RESPONSE, out var terminal);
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
                    DescribeSearch(data.GetProperty(JsonFields.ITEM));
                    break;
                case "response.completed":
                case "response.incomplete":
                case "response.failed":
                case "error":
                    data.TryGetProperty(JsonFields.RESPONSE, out var response);
                    try
                    {
                        if (kind == "response.completed")
                        {
                            return _parser.Parse(response);
                        }
                        if (kind == "response.incomplete")
                        {
                            var details = response.GetProperty(JsonFields.INCOMPLETE_DETAILS);
                            throw new InvalidDataException(
                                $"Incomplete model response ({details.Required(JsonFields.REASON)}).");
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

    private static bool UniqueFields(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            return value.EnumerateArray().All(UniqueFields);
        }
        if (value.ValueKind != JsonValueKind.Object)
        {
            return true;
        }
        var names = new HashSet<string>(StringComparer.Ordinal);
        return value.EnumerateObject().All(entry => names.Add(entry.Name) && UniqueFields(entry.Value));
    }

    private void DescribeSearch(JsonElement item)
    {
        if (item.Required(JsonFields.TYPE) == "web_search_call"
            && item.TryGetProperty(JsonFields.ACTION, out var action)
            && action.ValueKind == JsonValueKind.Object)
        {
            string kind = action.Required(JsonFields.TYPE);
            string detail = kind switch
            {
                "search" when action.TryGetProperty(JsonFields.QUERY, out var query) => query.ToString(),
                "search" when action.TryGetProperty(JsonFields.QUERIES, out var queries) => queries.ToString(),
                _ => action.ToString()
            };
            _trace.Detail("Search action", $"{kind} · {detail}");
        }
    }

    private readonly IResponseProgress _trace;
    private readonly IResponseDeserializer _parser;
}
