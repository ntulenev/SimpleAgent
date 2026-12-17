using System.Text.Json;
using Microsoft.Extensions.AI;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Exchanges standard chat messages with the research engine while preserving provider evidence.</summary>
internal static class ResearchTurn
{
    internal static ChatResponse ToResponse(ModelTurn turn)
    {
        var message = new ChatMessage(ChatRole.Assistant, turn.Answer);
        foreach (var call in turn.Calls)
        {
            var content = FunctionCallContent.CreateFromParsedArguments(call.Arguments, call.Id.Value, call.Name,
                static json =>
                {
                    using var document = JsonDocument.Parse(json, _strictJson);
                    return document.RootElement.Deserialize<Dictionary<string, object?>>();
                });
            content.RawRepresentation = call;
            message.Contents.Add(content);
        }
        return new ChatResponse(message)
        {
            ResponseId = turn.Id.Value,
            ConversationId = turn.Id.Value,
            RawRepresentation = turn,
            Usage = turn.Tokens is { } count ? new UsageDetails
            {
                TotalTokenCount = count,
                InputTokenCount = turn.InputTokens,
                OutputTokenCount = turn.OutputTokens
            } : null,
            FinishReason = turn.Calls.IsEmpty ? ChatFinishReason.Stop : ChatFinishReason.ToolCalls
        };
    }

    internal static ModelTurn FromResponse(ChatResponse response, bool structured, string? prefix = null)
    {
        // Middleware may have removed calls or replaced text. Read the current chat contents first.
        var original = response.RawRepresentation as ModelTurn;
        if (response.FinishReason == ChatFinishReason.Length || response.FinishReason == ChatFinishReason.ContentFilter
            || response.Messages.SelectMany(message => message.Contents).OfType<ErrorContent>().Any())
        {
            throw new InvalidDataException("The chat provider did not complete the research turn.");
        }
        var id = response.ConversationId ?? response.ResponseId
            ?? throw new InvalidDataException("Research requires a provider continuation ID.");
        var calls = response.Messages.SelectMany(message => message.Contents).OfType<FunctionCallContent>()
            .Where(call => !call.InformationalOnly)
            .Select(ReadCall);
        string answer = structured && original is null ? EvaluationAnswerFormat.Decode(response.Text) : response.Text;
        if (prefix is not null && response.FinishReason != ChatFinishReason.ToolCalls)
        {
            answer = DocumentReportFormat.Render(prefix, answer);
        }
        return new ModelTurn(new ResponseId(id), calls, answer, original?.Sources ?? [],
            checked((int?)response.Usage?.TotalTokenCount), original?.SearchStatuses ?? [])
        {
            InputTokens = response.Usage?.InputTokenCount,
            OutputTokens = response.Usage?.OutputTokenCount
        };
    }

    private static FunctionCall ReadCall(FunctionCallContent content)
    {
        var arguments = JsonSerializer.SerializeToElement(content.Arguments);
        if (content.RawRepresentation is FunctionCall original && content.CallId == original.Id.Value
            && content.Name == original.Name)
        {
            // Invalid provider input must still reach the tool-specific validator as submitted.
            if (content.Exception is not null)
            {
                return original;
            }
            using var raw = JsonDocument.Parse(original.Arguments);
            if (JsonElement.DeepEquals(raw.RootElement, arguments))
            {
                return original;
            }
        }
        return new FunctionCall(new ToolCallId(content.CallId), content.Name, arguments.GetRawText());
    }

    private static readonly JsonDocumentOptions _strictJson = new() { AllowDuplicateProperties = false };
}
