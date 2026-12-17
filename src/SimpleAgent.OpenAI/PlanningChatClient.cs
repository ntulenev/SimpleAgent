using System.ClientModel;
using System.Net;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpenAI.Responses;
using SimpleAgent.Models.Runs;

namespace SimpleAgent.OpenAI;

/// <summary>Uses the shared provider with client-side history for non-streaming planning and review.</summary>
public sealed class PlanningChatClient : DelegatingChatClient
{
    /// <summary>Configures a per-call deadline on the host's provider.</summary>
    /// <param name="provider">The shared Responses chat client.</param>
    /// <param name="options">Validated model and timeout settings.</param>
    public PlanningChatClient(IChatClient provider, IOptions<OpenAiOptions> options) : base(provider)
    {
        ArgumentNullException.ThrowIfNull(options);
        _responses = !options.Value.LocalHistory;
        _timeout = TimeSpan.FromSeconds(options.Value.TimeoutSeconds);
    }

    /// <inheritdoc/>
    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var request = options?.Clone() ?? new ChatOptions();
        if (request.ResponseFormat is ChatResponseFormatJson)
        {
            request.AdditionalProperties ??= [];
            request.AdditionalProperties[STRICT_SCHEMA] = true;
        }
        // Keep history local so compacted items cannot reappear through a server continuation.
#pragma warning disable OPENAI001
        if (_responses)
        {
            request.RawRepresentationFactory = _ => new CreateResponseOptions { StoredOutputEnabled = false };
        }
#pragma warning restore OPENAI001
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout);
        try
        {
            var response = await base.GetResponseAsync(messages, request, deadline.Token);
#pragma warning disable OPENAI001
            if (response.RawRepresentation is ResponseResult result && result.Status != ResponseStatus.Completed)
            {
                var error = new InvalidDataException("The stateless response did not complete.");
                FailedUsage.Attach(error, response.Usage?.TotalTokenCount, response.Usage?.InputTokenCount,
                    response.Usage?.OutputTokenCount);
                throw error;
            }
#pragma warning restore OPENAI001
            return response;
        }
        catch (ClientResultException ex) when (ex.Status > 0)
        {
            throw ProviderFailure.ForStatus((HttpStatusCode)ex.Status);
        }
        catch (OperationCanceledException canceled) when (!cancellationToken.IsCancellationRequested)
        {
            var failure = new TimeoutException("The stateless turn exceeded the model timeout.");
            if (canceled.Data[typeof(FailedUsage)] is FailedUsage usage)
            {
                failure.Data[typeof(FailedUsage)] = usage;
            }
            throw failure;
        }
    }

    /// <summary>Reads one assistant plan, retaining message boundaries and explicit response phases.</summary>
    /// <param name="response">The completed non-streaming response.</param>
    public static (string? Text, int Messages, int Blocks) ReadPlan(ChatResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
#pragma warning disable OPENAI001
        if (response.RawRepresentation is ResponseResult result)
        {
            var messages = result.OutputItems.OfType<MessageResponseItem>().ToArray();
            int blocks = messages.Sum(message => message.Content.Count);
            if (messages.Length == 0 || messages.Any(message => message.Role != MessageRole.Assistant
                || message.Status is MessageStatus.Incomplete or MessageStatus.InProgress
                || message.Content.Any(part => part.Kind != ResponseContentPartKind.OutputText)))
            {
                return (null, messages.Length, blocks);
            }
            var last = messages[^1];
            if (Phase(last) is not (null or FINAL) || messages.Length > 1 && (Phase(last) != FINAL
                || messages.SkipLast(1).Any(message => Phase(message) != COMMENTARY)))
            {
                return (null, messages.Length, blocks);
            }
            return (string.Concat(last.Content.Select(part => part.Text)), messages.Length, blocks);
        }
#pragma warning restore OPENAI001
        var replies = response.Messages;
        var text = replies.SelectMany(message => message.Contents).OfType<TextContent>().ToArray();
        return replies.Count == 1 && replies[0].Role == ChatRole.Assistant
            ? (string.Concat(text.Select(part => part.Text)), replies.Count, text.Length)
            : (null, replies.Count, text.Length);
    }

    // This SDK exposes the optional phase only through the raw JSON patch.
#pragma warning disable OPENAI001, SCME0001
    private static string? Phase(MessageResponseItem message) =>
        message.Patch.TryGetValue("$.phase"u8, out string? phase) ? phase : null;
#pragma warning restore OPENAI001, SCME0001

    /// <inheritdoc/>
    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This session requires a complete response per turn.");

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        // The host owns the shared provider.
    }

    private const string FINAL = "final_answer";
    private const string COMMENTARY = "commentary";
    private const string STRICT_SCHEMA = "strict";
    private readonly bool _responses;
    private readonly TimeSpan _timeout;
}
