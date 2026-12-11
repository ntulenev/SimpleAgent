using System.Text.Json;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Maps completed Responses API messages into validated model turns.</summary>
internal static class ResponseParser
{
    internal static ModelTurn Parse(JsonElement response)
    {
        try
        {
            return ReadTurn(response);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
    }

    private static ModelTurn ReadTurn(JsonElement response)
    {
        List<FunctionCall> calls = [];
        List<string> parts = [];
        List<string> searches = [];
        List<SourceCitation> sources = [];
        foreach (JsonElement item in response.GetProperty("output").EnumerateArray())
        {
            switch (item.GetProperty("type").GetString())
            {
                case "function_call":
                    calls.Add(new(new ToolCallId(item.Required("call_id")), item.Required("name"),
                        item.Required("arguments")));
                    break;
                case "web_search_call":
                    bool reported = item.TryGetProperty("status", out var status)
                        && status.ValueKind == JsonValueKind.String;
                    searches.Add(reported ? status.GetString()! : "unreported");
                    break;
                case "message":
                    ReadMessage(item, parts, sources);
                    break;
            }
        }

        int? tokens = response.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object &&
            usage.TryGetProperty("total_tokens", out var total) && total.ValueKind == JsonValueKind.Number &&
            total.TryGetInt32(out int count) ? count : null;
        return new(new ResponseId(response.Required("id")), calls, string.Join("\n", parts), sources, tokens, searches);
    }

    private static void ReadMessage(JsonElement item, List<string> parts, List<SourceCitation> sources)
    {
        foreach (JsonElement part in item.GetProperty("content").EnumerateArray())
        {
            switch (part.Required("type"))
            {
                case "output_text":
                    parts.Add(part.Required("text"));
                    if (part.TryGetProperty("annotations", out var annotations))
                    {
                        foreach (JsonElement citation in annotations.EnumerateArray())
                        {
                            if (citation.Required("type") == "url_citation")
                            {
                                sources.Add(new SourceCitation(citation.Required("title"), citation.Required("url")));
                            }
                        }
                    }

                    break;
                case "refusal":
                    parts.Add(part.Required("refusal"));
                    break;
            }
        }
    }
}

/// <summary>Checks required string fields at the Responses protocol boundary.</summary>
internal static class JsonFields
{
    internal static string Required(this JsonElement element, string property) =>
        element.GetProperty(property).GetString() ?? throw new InvalidDataException($"Missing {property}.");
}
