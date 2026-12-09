using System.Text.Json;

namespace SimpleAgent.OpenAI;

/// <summary>Identifies one local function requested by a completed response.</summary>
/// <param name="Id">The correlation ID required when sending the result.</param>
/// <param name="Name">The registered tool name.</param>
/// <param name="Arguments">The model's JSON argument object.</param>
internal sealed record FunctionCall(string Id, string Name, string Arguments);

/// <summary>Collects the visible output and pending work of one model turn.</summary>
/// <param name="Id">The response ID used to continue the run.</param>
/// <param name="Calls">Local functions to execute before continuing.</param>
/// <param name="Answer">Visible assistant text, including inline links.</param>
/// <param name="Sources">Source titles and URLs annotated by the API.</param>
/// <param name="Tokens">Total billable-context token count reported for this turn.</param>
internal sealed record ResponseTurn(string Id, List<FunctionCall> Calls, string Answer,
    List<string> Sources, int? Tokens)
{
    internal static ResponseTurn Parse(JsonElement response)
    {
        List<FunctionCall> calls = [];
        List<string> parts = [];
        List<string> sources = [];
        foreach (JsonElement item in response.GetProperty("output").EnumerateArray())
        {
            switch (item.GetProperty("type").GetString())
            {
                case "function_call":
                    calls.Add(new(item.Required("call_id"), item.Required("name"), item.Required("arguments")));
                    break;
                case "message":
                    ReadMessage(item, parts, sources);
                    break;
            }
        }

        int? tokens = response.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object
            ? usage.GetProperty("total_tokens").GetInt32() : null;
        return new(response.Required("id"), calls, string.Join("\n", parts), sources, tokens);
    }

    private static void ReadMessage(JsonElement item, List<string> parts, List<string> sources)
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
                                sources.Add($"{citation.Required("title")}  {citation.Required("url")}");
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
