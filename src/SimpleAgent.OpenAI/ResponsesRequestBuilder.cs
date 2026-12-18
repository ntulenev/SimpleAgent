using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Maps a research turn to standard chat messages, tool declarations and model options.</summary>
internal static class ResponsesRequestBuilder
{
    internal static bool IsEvaluation(ChatOptions options) =>
        options.ResponseFormat is ChatResponseFormatJson { SchemaName: EvaluationAnswerFormat.NAME };

    internal static async Task<(IList<ChatMessage> Messages, ChatOptions Options)> BuildAsync(
        AgentTask task, ToolContinuation? continuation, OpenAiOptions options, IResponseProgress trace,
        TimeProvider timeProvider, CancellationToken token, IReadOnlyList<string>? notes, string? codexModel = null)
    {
        ArgumentNullException.ThrowIfNull(task);
        bool local = options.LocalHistory;
        if (local && !options.UseCodex && task.Attachment?.Audio is not null)
        {
            throw new NotSupportedException("Audio transcription requires the Responses configuration.");
        }
        bool directDocument = continuation is null && task.OffersBuiltInTool(ToolNames.OPEN_DOCUMENT)
            && _documentLink.IsMatch(task.Question);
        bool linkedPage = continuation is null && task.OffersBuiltInTool(ToolNames.READ_WEB_PAGE)
            && MentionsWebPage(task.Question);
        bool readingDocument = continuation?.Outputs.Any(result => result.DocumentSource is not null) == true;
        bool canSearchWeb = (!local || options.UseCodex) && task.OffersBuiltInTool(ToolNames.WEB)
            && !(directDocument || linkedPage || readingDocument);
        var provider = new ResearchContextProvider(task, continuation, canSearchWeb, timeProvider, notes);
        var prompt = await provider.ResolveAsync(token);
        var settings = new ResearchSettings(task.ExternalTools.Keys.ToHashSet(StringComparer.Ordinal),
            canSearchWeb && !task.IsFinalTurn && !directDocument
                ? Math.Min(MAX_HOSTED_CALLS_PER_TURN, task.RemainingToolCalls ?? MAX_HOSTED_CALLS_PER_TURN) : null,
            !options.UseCodex && options.Model == OpenAiOptions.DEFAULT_MODEL &&
            (task.CompletedTurns >= REASONING_THRESHOLD || task.PendingChecks > 0)
                ? task.CanQueryAcrossFiles ? "medium" : "low" : null);
        var chat = new ChatOptions
        {
            ModelId = options.UseCodex ? codexModel : options.Model,
            ConversationId = local ? null : continuation?.Origin.Id.Value ?? task.PreviousResponse?.Value,
            Instructions = prompt.Instructions,
            MaxOutputTokens = MAX_OUTPUT_TOKENS,
            Tools = prompt.Tools?.ToList() ?? [],
            ToolMode = task.IsFinalTurn ? ChatToolMode.None
                : directDocument ? ChatToolMode.RequireSpecific(ToolNames.OPEN_DOCUMENT) : null,
            AllowMultipleToolCalls = task.PreferSequentialOpens ? false : null,
            AdditionalProperties = local ? null : new() { [ResearchSettings.KEY] = settings }
        };
        if (options.UseCodex && canSearchWeb && task.IsBackgroundStep && continuation is null
            && task.Files.IsEmpty && !_webLink.IsMatch(task.Question)
            && !task.ExternalTools.ContainsKey(ToolNames.READ_WEB_PAGE))
        {
            // До первого поиска у фоновой задачи без ссылок нет страницы для чтения.
            chat.Tools = chat.Tools.Where(tool => tool.Name != ToolNames.READ_WEB_PAGE).ToList();
        }
        if (options.UseCodex && options.PersistCodex)
        {
            chat.AdditionalProperties = new() { [OpenAiOptions.PERSIST_CODEX_KEY] = true };
        }
        bool supportsSchema = !local || options.UseCodex;
        bool structuredAnswers = options.UseCodex || !local && options.Model == OpenAiOptions.DEFAULT_MODEL;
        if (supportsSchema && task.ExtractFacts)
        {
            chat.ResponseFormat = _facts;
        }
        else if (structuredAnswers && task.ReportPrefix is not null)
        {
            chat.ResponseFormat = DocumentReportFormat.Schema;
            chat.Instructions += Environment.NewLine + DocumentReportFormat.INSTRUCTIONS;
        }
        else if (structuredAnswers && task.IsFinalTurn && task.AnswerOnly)
        {
            var format = JsonSerializer.SerializeToElement(EvaluationAnswerFormat.Text).GetProperty(JsonFields.FORMAT);
            chat.ResponseFormat = ChatResponseFormat.ForJsonSchema(
                format.GetProperty(JsonFields.SCHEMA), format.Required(JsonFields.NAME));
        }

        if (local && chat.Tools.Count == 0)
        {
            chat.Tools = null;
            chat.ToolMode = null;
        }
        if (continuation?.IsSearchRetry == true)
        {
            trace.Detail("Web search", "Retrying after a provider failure");
        }
        else if (continuation?.IsCheckpointRetry == true)
        {
            trace.Detail("Checkpoint", "Retrying after an unverified answer");
        }

        if (trace is IResponseDiagnostics diagnostics)
        {
            var advertised = (chat.Tools ?? []).Select(tool => tool is HostedWebSearchTool ? ToolNames.WEB : tool.Name);
            string choice = task.IsFinalTurn ? "none" : directDocument ? ToolNames.OPEN_DOCUMENT : "auto";
            int outputs = continuation?.Outputs.Length ?? 0;
            var endpoint = options.ChatEndpoint is { } uri ? new Uri(uri,
                "chat/completions") : ResponsesClient.Endpoint;
            string target = options.UseCodex ? "Codex App Server" : $"POST {endpoint}\nModel: {options.Model}";
            diagnostics.Trace(options.UseCodex ? "ChatGPT request" : "HTTP request", $"{target} · " +
                $"timeout: {options.TimeoutSeconds}s" +
                (options.UseCodex ? "\n" : $" · output limit: {MAX_OUTPUT_TOKENS} tokens\n") +
                $"Previous response: {chat.ConversationId ?? "none"} · " +
                $"tool results submitted: {outputs}\nTool choice: {choice}\nTools: {string.Join(", ", advertised)}");
        }

        var messages = prompt.Messages?.ToList() ?? [];
        if (continuation is { Outputs.IsEmpty: false })
        {
            messages.Add(new ChatMessage(ChatRole.Tool, continuation.Outputs.Select(result =>
                (AIContent)new FunctionResultContent(result.Call.Id.Value,
                    (local || options.UseCodex) && result.Image is not null ? IMAGE_FOLLOWS :
                        ToolOutput(result, task.Question, options.ResultLimit, trace))).ToList()));
            if (local || options.UseCodex)
            {
                foreach (var result in continuation.Outputs.Where(result => result.Image is not null))
                {
                    messages.Add(new ChatMessage(ChatRole.User, [
                        new TextContent($"Image returned by tool call {result.Call.Id.Value}"),
                        new DataContent(result.Image!.Jpeg.ToArray(), "image/jpeg")]));
                }
            }
        }
        return (messages, chat);
    }

    private static object ToolOutput(ToolExecution result, string question, int? limit, IResponseProgress trace)
    {
        string output = result.Output;
        if (limit is { } tokens && result.Image is null)
        {
            output = ResearchWindow.Excerpt(output, question, tokens);
            if (output != result.Output)
            {
                trace.Detail("Context", $"Condensed {result.Call.Name} output to at most {tokens} text tokens.");
            }
        }
        if (result.Checkpoint is { Verified: true } check)
        {
            return JsonSerializer.Serialize(new
            {
                result = output,
                checkpoint = new
                {
                    requirement = check.Requirement,
                    source = check.Source,
                    evidence = check.Evidence
                }
            });
        }

        if (result.Image is not { } image)
        {
            return output;
        }

        string url = "data:image/jpeg;base64," + Convert.ToBase64String(image.Jpeg.AsSpan());
        return new[] { new { type = "input_image", image_url = url, detail = "low" } };
    }

    private static bool MentionsWebPage(string question) => _webLink.Matches(question).Any(match =>
        Uri.TryCreate(match.Value.TrimEnd(_sentencePunctuation), UriKind.Absolute, out var link) &&
        Path.GetExtension(link.AbsolutePath).ToLowerInvariant() is "" or ".html" or ".htm"
            or ".php" or ".asp" or ".aspx");

    private static readonly char[] _sentencePunctuation = ['.', ',', ';', '!', ')', ']'];
    private static readonly Regex _webLink = new("""https://[^\s<>"']+""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex _documentLink = new(
        """https://[^/\s<>"']+/[^\s<>"'?#]*\.(?:pdf|csv|xlsx)(?=[?#\s)\]>"',;!]|\.(?:\s|$)|$)""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private const string IMAGE_FOLLOWS = "Image supplied after the tool results.";
    private const int MAX_OUTPUT_TOKENS = 1024;
    private const int REASONING_THRESHOLD = 2;
    private const int MAX_HOSTED_CALLS_PER_TURN = 3;
    private static readonly ChatResponseFormat _facts = ChatResponseFormat.ForJsonSchema(
        JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new
            {
                facts = new { type = "array", items = new { type = "string" } },
                question = new { type = "string" },
                conflict = new { type = "string" },
                needsLookup = new { type = "boolean" }
            },
            required = new[] { "facts", "question", "conflict", "needsLookup" },
            additionalProperties = false
        }), "document_facts");
}
