using System.Text.Json;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Maps completed Responses API messages into validated model turns.</summary>
internal sealed class ResponseParser : IResponseDeserializer
{
    internal ResponseParser(bool structuredAnswer) => _structuredAnswer = structuredAnswer;

    /// <inheritdoc/>
    public ModelTurn Parse(JsonElement response, IReadOnlyList<string> searches)
    {
        ArgumentNullException.ThrowIfNull(searches);
        try
        {
            return ReadTurn(response, searches);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
    }

    private ModelTurn ReadTurn(JsonElement response, IReadOnlyList<string> searches)
    {
        List<FunctionCall> calls = [];
        List<string> parts = [];
        List<SourceCitation> sources = [];
        foreach (JsonElement item in response.GetProperty(JsonFields.OUTPUT).EnumerateArray())
        {
            switch (item.GetProperty(JsonFields.TYPE).GetString())
            {
                case "function_call":
                    calls.Add(new(new ToolCallId(item.Required(JsonFields.CALL_ID)), item.Required(JsonFields.NAME),
                        item.Required(JsonFields.ARGUMENTS)));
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

        var usage = ResponseUsage.Read(response);
        if (!usage.IsConsistent)
        {
            throw new InvalidDataException("Invalid provider token counts.");
        }
        int? tokens = checked((int?)usage.Total);
        return new(new ResponseId(response.Required(JsonFields.ID)), calls, string.Join("\n",
            parts), sources, tokens, searches)
        {
            InputTokens = usage.Input,
            OutputTokens = usage.Output
        };
    }

    private void ReadMessage(JsonElement item, ICollection<string> parts, ICollection<SourceCitation> sources)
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
