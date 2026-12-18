using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OpenAI.Responses;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Turns;
using Provider = OpenAI.Responses.ResponsesClient;

namespace SimpleAgent.OpenAI;

// Responses is marked experimental by the OpenAI SDK used by Microsoft.Extensions.AI.OpenAI 10.11.
#pragma warning disable OPENAI001
/// <summary>Runs one provider turn with either server-side or process-local history.</summary>
public sealed class ResponsesClient : IModelClient
{
    /// <summary>Identifies the embedded prompt templates used by the research provider.</summary>
    public static string PromptRevision => Presentation.AgentInstructions.Revision;

    /// <summary>Creates a streaming client for a single run.</summary>
    /// <param name="http">The session's HTTP transport.</param>
    /// <param name="options">The validated credentials, model and deadline.</param>
    /// <param name="trace">The sink for visible protocol events.</param>
    public ResponsesClient(HttpClient http, IOptions<OpenAiOptions> options, IResponseProgress trace)
        : this(http, options, trace, TimeProvider.System) { }

    /// <summary>Creates a streaming client with a host-provided clock.</summary>
    /// <param name="http">The session's HTTP transport.</param>
    /// <param name="options">The validated credentials, model and deadline.</param>
    /// <param name="trace">The sink for visible protocol events.</param>
    /// <param name="timeProvider">The clock supplying the local date for each chat request.</param>
    public ResponsesClient(HttpClient http, IOptions<OpenAiOptions> options, IResponseProgress trace,
        TimeProvider timeProvider) : this(CreateProvider(http, options, trace), options, trace, timeProvider) { }

    /// <summary>Creates a streaming client for a single run.</summary>
    /// <param name="provider">The host's chat client for model requests.</param>
    /// <param name="options">The validated credentials, model and deadline.</param>
    /// <param name="trace">The sink for visible protocol events.</param>
    /// <param name="timeProvider">The clock supplying the local date for each chat request.</param>
    public ResponsesClient(IChatClient provider, IOptions<OpenAiOptions> options, IResponseProgress trace,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(trace);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
        _options = options.Value;
        _trace = trace;
        _provider = provider;
        _history = _options.LocalHistory ? new LocalChatHistory() : null;
    }

    /// <summary>Adds explicit profile recall to the first research request.</summary>
    /// <param name="provider">The selected chat provider.</param>
    /// <param name="options">The model configuration.</param>
    /// <param name="trace">The protocol diagnostics sink.</param>
    /// <param name="timeProvider">The request clock.</param>
    /// <param name="memory">The read-only research memory capability.</param>
    public ResponsesClient(IChatClient provider, IOptions<OpenAiOptions> options, IResponseProgress trace,
        TimeProvider timeProvider, IResearchMemory memory) : this(provider, options, trace, timeProvider)
    {
        ArgumentNullException.ThrowIfNull(memory);
        _memory = memory;
    }

    /// <summary>Creates the shared OpenAI provider for standard chat and lossless Responses streams.</summary>
    /// <param name="http">The host-owned transport.</param>
    /// <param name="options">Validated provider settings.</param>
    /// <param name="trace">The host's protocol diagnostics.</param>
    public static IChatClient CreateProvider(HttpClient http, IOptions<OpenAiOptions> options, IResponseProgress trace)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(trace);
        if (options.Value.ChatEndpoint is { } endpoint)
        {
            if (!options.Value.IsValidChatEndpoint)
            {
                throw new ArgumentException("Invalid Chat Completions endpoint or credentials.", nameof(options));
            }
            var chat = new global::OpenAI.OpenAIClientOptions
            {
                Endpoint = endpoint,
                Transport = new HttpClientPipelineTransport(http),
                RetryPolicy = new ClientRetryPolicy(0),
                NetworkTimeout = TimeSpan.FromSeconds(options.Value.TimeoutSeconds)
            };
            chat.AddPolicy(new ResponseDiagnosticsPolicy(trace), PipelinePosition.PerCall);
            var key = string.IsNullOrWhiteSpace(options.Value.ChatApiKey) ? LOOPBACK_KEY : options.Value.ChatApiKey;
            return new global::OpenAI.Chat.ChatClient(options.Value.Model, new ApiKeyCredential(key), chat)
                .AsIChatClient();
        }
        var settings = new ResponsesClientOptions
        {
            Transport = new HttpClientPipelineTransport(http),
            RetryPolicy = new ClientRetryPolicy(0),
            NetworkTimeout = TimeSpan.FromSeconds(options.Value.TimeoutSeconds)
        };
        settings.AddPolicy(new ResponseDiagnosticsPolicy(trace), PipelinePosition.PerCall);
        var sdk = new Provider(new ApiKeyCredential(options.Value.ApiKey), settings);
        return new ResearchChatClient(sdk, options.Value.Model, trace);
    }

    /// <inheritdoc/>
    public async Task<ModelTurn> SendAsync(AgentTask task, ToolContinuation? continuation, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(task);
        token.ThrowIfCancellationRequested();
        System.Diagnostics.Activity.Current?.SetTag("agent.prompt.revision", PromptRevision);
        var notes = continuation is null && _memory is not null
            ? await _memory.RecallAsync(task.Question, token) : null;
        if (notes is { Count: > 0 })
        {
            _trace.Detail("Memory", $"Included {notes.Count} matching local notes.");
        }
        var (messages, options) = await ResponsesRequestBuilder.BuildAsync(task, continuation, _options,
            _trace, _timeProvider, token, notes,
            _options.UseCodex ? _provider.GetService<ChatClientMetadata>()?.DefaultModelId : null);
        bool evaluation = ResponsesRequestBuilder.IsEvaluation(options);
        string? prefix = options.ResponseFormat == DocumentReportFormat.Schema ? task.ReportPrefix : null;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));
        ChatResponse? reply = null;
        try
        {
            if (_history is not null)
            {
                var history = _history.Prepare(continuation?.Origin.Id ?? task.PreviousResponse, messages);
                ResearchWindow.Fit(history, options, _options.Window!.Value, _trace);
                deadline.Token.ThrowIfCancellationRequested();
                reply = await _provider.GetResponseAsync(history, options, deadline.Token);
                return _history.Complete(history, reply, evaluation, prefix);
            }
            if (_options.Window is not null || _trace is IContextObserver)
            {
                ResearchWindow.Fit(messages, options, _options.Window, _trace);
            }
            deadline.Token.ThrowIfCancellationRequested();
            reply = await _provider.GetResponseAsync(messages, options, deadline.Token);
            return ResearchTurn.FromResponse(reply, evaluation, prefix);
        }
        catch (Exception error) when (reply is not null)
        {
            var searches = (reply.RawRepresentation as ModelTurn)?.SearchStatuses ?? [];
            FailedUsage.Attach(error, reply.Usage?.TotalTokenCount, reply.Usage?.InputTokenCount,
                reply.Usage?.OutputTokenCount, searches.Length, searches.Count(ToolCallStatus.IsFailure));
            throw;
        }
        catch (ClientResultException ex) when (ex.Status > 0)
        {
            throw ProviderFailure.ForStatus((HttpStatusCode)ex.Status);
        }
        catch (OperationCanceledException canceled) when (!token.IsCancellationRequested)
        {
            var failure = new TimeoutException($"The model turn exceeded {_options.TimeoutSeconds} seconds.");
            if (canceled.Data[typeof(FailedUsage)] is FailedUsage usage)
            {
                failure.Data[typeof(FailedUsage)] = usage;
            }
            throw failure;
        }
    }

    internal static Uri Endpoint { get; } = new("https://api.openai.com/v1/responses");
    private const string LOOPBACK_KEY = "local";
    private readonly IResearchMemory? _memory;
    private readonly LocalChatHistory? _history;
    private readonly TimeProvider _timeProvider;
    private readonly IChatClient _provider;
    private readonly OpenAiOptions _options;
    private readonly IResponseProgress _trace;
}
#pragma warning restore OPENAI001
