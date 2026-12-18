using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Logic;

/// <summary>Adapts one task's provider turns and evidence to the framework's stateful chat protocol.</summary>
internal sealed class RunChatClient : IChatClient
{
    internal RunChatClient(RunContext run)
    {
        ArgumentNullException.ThrowIfNull(run);
        _run = run;
        Middleware = new ToolInvocationMiddleware(run);
    }

    internal ToolInvocationMiddleware Middleware { get; }

    internal void BindFunctions(FunctionInvokingChatClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        // The framework needs a live view as each model turn replaces the available tools.
        client.AdditionalTools = _functions.AsReadOnly();
    }

    internal async Task<ToolApprovalResponseContent> DecideAsync(ToolApprovalRequestContent request,
        IToolApproval? channel, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var call = _pending?.Calls.SingleOrDefault(item => item.Id.Value == request.ToolCall.CallId)
            ?? throw new InvalidDataException("Unknown approval request.");
        bool approved = _run.RecordedDecision(call) ?? (!_run.RequiresApproval(call.Name)
            || channel is not null && await channel.ApproveAsync(call, token));
        if (!approved)
        {
            _denied.Add(call.Id.Value, _run.Reject(call));
        }
        return request.CreateResponse(approved);
    }

    /// <inheritdoc/>
    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        AcceptInput(messages, options);
        var (turn, response) = await _run.RequestAsync(cancellationToken);
        var message = new ChatMessage(ChatRole.Assistant, response.Answer);
        _functions.Clear();
        if (response.Calls.IsEmpty)
        {
            // Validate evidence before the agent reports a successful completion to telemetry.
            message.RawRepresentation = _run.History.TryRecover(response, turn)
                ? _run.History.Last
                : _run.History.Complete(response);
        }
        else
        {
            _pending = response;
            message.RawRepresentation = response;
            RunFunction.Bind(_run, turn, _functions);
            foreach (var call in response.Calls)
            {
                message.Contents.Add(RunFunction.Request(turn, call));
            }
        }

        return new ChatResponse(message)
        {
            ResponseId = response.Id.Value,
            ConversationId = response.Id.Value,
            FinishReason = response.Calls.IsEmpty ? ChatFinishReason.Stop : ChatFinishReason.ToolCalls,
            Usage = response.Tokens is { } tokens ? new UsageDetails { TotalTokenCount = tokens } : null
        };
    }

    private void AcceptInput(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        if (_pending is null)
        {
            // The harness resumes the same session with no new user input. The provider adapter
            // maps the typed retry to a versioned developer instruction.
            if (_run.History.Last is { Outputs.IsEmpty: true, IsEvidenceRetry: false } retry)
            {
                if (options?.ConversationId != retry.Origin.Id.Value || messages.Any())
                {
                    throw new InvalidDataException("Expected a recovery of the previous response without new input.");
                }

                return;
            }

            var input = messages.Single();
            if (input.Role != ChatRole.User || input.Text != _run.Question)
            {
                throw new InvalidDataException("Expected the original task as the first user message.");
            }
            return;
        }

        if (options?.ConversationId != _pending.Id.Value)
        {
            throw new InvalidDataException("The tool results belong to a different response.");
        }

        var outputs = messages.SelectMany(message => message.Contents).Select(ReadExecution)
            .ToDictionary(result => result.Call.Id.Value);
        if (outputs.Count != _pending.Calls.Length)
        {
            throw new InvalidDataException("Expected one result per tool call.");
        }
        _run.History.Append(_pending, _pending.Calls.Select(call => outputs[call.Id.Value]));
        _pending = null;
    }

    private ToolExecution ReadExecution(AIContent content)
    {
        if (content is FunctionResultContent denied && _denied.Remove(denied.CallId, out var rejection))
        {
            return rejection;
        }
        if (content is FunctionResultContent { RawRepresentation: ToolExecution result } function
            && function.CallId == result.Call.Id.Value)
        {
            return result;
        }

        throw new InvalidDataException("Expected a correlated tool execution.");
    }

    /// <inheritdoc/>
    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // Live provider events already flow to the UI. Publish only validated turns to the framework.
        var response = await GetResponseAsync(messages, options, cancellationToken);
        foreach (var update in response.ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    /// <inheritdoc/>
    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    /// <inheritdoc/>
    public void Dispose() => _functions.Clear();

    private readonly List<AITool> _functions = [];
    private readonly RunContext _run;
    private readonly Dictionary<string, ToolExecution> _denied = [];
    private ModelTurn? _pending;
}
