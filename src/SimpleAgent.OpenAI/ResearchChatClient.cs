using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.Extensions.AI;
using SimpleAgent.Models.Tools;
using Provider = OpenAI.Responses.ResponsesClient;

namespace SimpleAgent.OpenAI;

#pragma warning disable OPENAI001
/// <summary>Uses the OpenAI SDK protocol overload when research requires lossless hosted search events.</summary>
internal sealed class ResearchChatClient : DelegatingChatClient
{
    internal ResearchChatClient(Provider sdk, string model, IResponseProgress trace) : base(CreateClient(sdk, model))
    {
        ArgumentNullException.ThrowIfNull(trace);
        _sdk = sdk;
        _trace = trace;
    }

    /// <inheritdoc/>
    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (options?.AdditionalProperties?.TryGetValue(ResearchSettings.KEY, out var value) != true
            || value is not ResearchSettings settings)
        {
            return await base.GetResponseAsync(messages, options, cancellationToken);
        }

        // Preserve unreported token counts and search statuses that the typed SDK normalizes or rejects.
        using var body = BinaryContent.Create(BinaryData.FromObjectAsJson(Payload(messages, options, settings)));
        var request = new RequestOptions { BufferResponse = false, CancellationToken = cancellationToken };
        using var response = (await _sdk.CreateResponseAsync(body, request)).GetRawResponse();
        var stream = response.ContentStream ?? throw new EndOfStreamException("Missing response stream.");
        var parser = new ResponseParser(ResponsesRequestBuilder.IsEvaluation(options));
        var reader = new ResponsesStreamReader(_trace, parser);
        var turn = await reader.ReadStreamAsync(stream, cancellationToken);
        return ResearchTurn.ToResponse(turn);
    }

    private static IChatClient CreateClient(Provider sdk, string model)
    {
        ArgumentNullException.ThrowIfNull(sdk);
        ArgumentNullException.ThrowIfNull(model);
        return sdk.AsIChatClient(model);
    }

    private static Dictionary<string, object> Payload(IEnumerable<ChatMessage> messages,
        ChatOptions options, ResearchSettings settings)
    {
        var payload = new Dictionary<string, object>
        {
            [JsonFields.MODEL] = options.ModelId ?? throw new InvalidDataException("Missing model."),
            [JsonFields.INSTRUCTIONS] = options.Instructions ?? throw new InvalidDataException("Missing instructions."),
            [JsonFields.INPUT] = Input(messages.ToArray()),
            [JsonFields.TOOLS] = (options.Tools ?? []).Select(tool => Definition(tool, settings)),
            [JsonFields.MAX_OUTPUT_TOKENS] = options.MaxOutputTokens
                ?? throw new InvalidDataException("Missing output limit."),
            [JsonFields.STREAM] = true,
            [JsonFields.STORE] = true
        };
        if (settings.Effort is { } effort)
        {
            payload[JsonFields.REASONING] = new { effort };
        }
        if (settings.SearchLimit is { } limit)
        {
            payload[JsonFields.MAX_TOOL_CALLS] = limit;
        }
        if (options.AllowMultipleToolCalls is { } parallel)
        {
            payload[JsonFields.PARALLEL_TOOL_CALLS] = parallel;
        }
        if (options.ResponseFormat is ChatResponseFormatJson format)
        {
            payload[JsonFields.TEXT] = new
            {
                format = new
                {
                    type = "json_schema",
                    name = format.SchemaName,
                    strict = true,
                    schema = format.Schema
                }
            };
        }
        if (options.ToolMode == ChatToolMode.None)
        {
            payload[JsonFields.TOOL_CHOICE] = "none";
        }
        else if (options.ToolMode is RequiredChatToolMode { RequiredFunctionName: { } name })
        {
            payload[JsonFields.TOOL_CHOICE] = new { type = "function", name };
        }
        if (options.ConversationId is { } previous)
        {
            payload[JsonFields.PREVIOUS_RESPONSE_ID] = previous;
        }
        return payload;
    }

    private static object Input(ChatMessage[] messages)
    {
        if (messages is [var first])
        {
            if (first.Role == ChatRole.User)
            {
                return first.Text;
            }
            if (first.Role == ChatRole.Tool)
            {
                return first.Contents.Cast<FunctionResultContent>().Select(result =>
                    new { type = "function_call_output", call_id = result.CallId, output = result.Result });
            }
        }
        return messages.Select(message => new { role = message.Role.Value, content = message.Text });
    }

    private static object Definition(AITool tool, ResearchSettings settings) => tool switch
    {
        HostedWebSearchTool => new { type = ToolNames.WEB },
        AIFunctionDeclaration function => new
        {
            type = "function",
            name = function.Name,
            description = function.Description,
            parameters = function.JsonSchema,
            strict = !settings.ExternalNames.Contains(function.Name)
        },
        _ => throw new InvalidDataException("Unsupported research tool declaration.")
    };

    private readonly Provider _sdk;
    private readonly IResponseProgress _trace;
}
#pragma warning restore OPENAI001
