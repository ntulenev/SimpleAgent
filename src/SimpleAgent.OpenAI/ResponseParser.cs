using System.Text.Json;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Maps completed Responses API messages into validated model turns.</summary>
internal sealed class ResponseParser : IResponseDeserializer
{
    internal ResponseParser(bool structuredAnswer) => _structuredAnswer = structuredAnswer;

    /// <inheritdoc/>
    public ModelTurn Parse(JsonElement response)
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

    private ModelTurn ReadTurn(JsonElement response)
    {
        List<FunctionCall> calls = [];
        List<string> parts = [];
        List<string> searches = [];
        List<SourceCitation> sources = [];
        foreach (JsonElement item in response.GetProperty(JsonFields.OUTPUT).EnumerateArray())
        {
            switch (item.GetProperty(JsonFields.TYPE).GetString())
            {
                case "function_call":
                    calls.Add(new(new ToolCallId(item.Required(JsonFields.CALL_ID)), item.Required(JsonFields.NAME),
                        item.Required(JsonFields.ARGUMENTS)));
                    break;
                case "web_search_call":
                    bool reported = item.TryGetProperty(JsonFields.STATUS, out var status)
                        && status.ValueKind == JsonValueKind.String;
                    searches.Add(reported ? status.GetString()! : "unreported");
                    break;
                case "message":
                    ReadMessage(item, parts, sources);
                    break;
            }
        }

        if (_structuredAnswer && parts.Count > 1)
        {
            throw new InvalidDataException("Expected a single evaluation answer.");
        }

        int? tokens = response.TryGetProperty(JsonFields.USAGE, out var usage)
            && usage.ValueKind == JsonValueKind.Object &&
            usage.TryGetProperty(JsonFields.TOTAL_TOKENS, out var total) && total.ValueKind == JsonValueKind.Number &&
            total.TryGetInt32(out int count) ? count : null;
        static long? Count(JsonElement details, string field) =>
            details.ValueKind == JsonValueKind.Object && details.TryGetProperty(field, out var value)
            && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long amount) && amount >= 0
                ? amount : null;
        return new(new ResponseId(response.Required(JsonFields.ID)), calls, string.Join("\n",
            parts), sources, tokens, searches)
        {
            InputTokens = Count(usage, "input_tokens"),
            OutputTokens = Count(usage, "output_tokens")
        };
    }

    private void ReadMessage(JsonElement item, List<string> parts, List<SourceCitation> sources)
    {
        foreach (JsonElement part in item.GetProperty(JsonFields.CONTENT).EnumerateArray())
        {
            switch (part.Required(JsonFields.TYPE))
            {
                case "output_text":
                    string text = part.Required(JsonFields.TEXT);
                    parts.Add(_structuredAnswer ? EvaluationAnswerFormat.Decode(text) : text);
                    if (part.TryGetProperty(JsonFields.ANNOTATIONS, out var annotations))
                    {
                        foreach (JsonElement citation in annotations.EnumerateArray())
                        {
                            if (citation.Required(JsonFields.TYPE) == "url_citation")
                            {
                                sources.Add(new SourceCitation(citation.Required(JsonFields.TITLE),
                                    citation.Required(JsonFields.URL)));
                            }
                        }
                    }

                    break;
                case "refusal":
                    parts.Add(part.Required(JsonFields.REFUSAL));
                    break;
            }
        }
    }

    private readonly bool _structuredAnswer;
}
