using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using SimpleAgent.OpenAI;
using SimpleAgent.Terminal;
using Xunit;
using FunctionCall = SimpleAgent.Models.Turns.FunctionCall;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class ReviewAgentTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreservesCountsAfterReceivingReviewAsync(bool truncated)
    {
        using var provider = new CodexProvider(Options.Create(new CodexOptions()));
        using var client = provider.AsBuilder().Use((_, _, _, _) => Task.FromResult(
            new ChatResponse(new ChatMessage(ChatRole.Assistant, "Reviewed"))
            {
                FinishReason = truncated ? ChatFinishReason.Length : ChatFinishReason.Stop,
                Usage = new UsageDetails { InputTokenCount = 3, OutputTokenCount = 4, TotalTokenCount = 7 }
            }), null).Build();
        var reviewer = new ReviewAgent(client);
        Task<ModelTurn> ReviewAsync() => reviewer.ReviewAsync(new AgentTask("Check", false, null),
            new RunResult(Draft(), []), default);
        if (truncated)
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(ReviewAsync);
            Assert.Equal(new FailedUsage(7, 3, 4), error.Data[typeof(FailedUsage)]);
            return;
        }
        var result = await ReviewAsync();
        Assert.Equal(7, result.Tokens);
        Assert.Equal(3, result.InputTokens);
        Assert.Equal(4, result.OutputTokens);
    }

    [Fact]
    public async Task MissingInputsAreRejectedBeforeProviderCallsAsync()
    {
        var handler = new ScriptedHandler();
        using var http = new HttpClient(handler);
        var config = Options.Create(new OpenAiOptions { ApiKey = "fixture" });
        var trace = new DiagnosticEvents();
        var client = new TranscriptionClient(http, config, trace);
        var call = new FunctionCall(new ToolCallId("test"), "transcribe", "{}");
        var missing = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            client.TranscribeAsync(call, null!, default));
        Assert.Equal("audio", missing.ParamName);
        var provider = new CodexProvider(Options.Create(new CodexOptions()));
        var review = new ReviewAgent(provider);
        Assert.Equal("task", (await Assert.ThrowsAsync<ArgumentNullException>(() =>
            review.ReviewAsync(null!, null!, default))).ParamName);
        Assert.Equal("draft", (await Assert.ThrowsAsync<ArgumentNullException>(() =>
            review.ReviewAsync(new AgentTask("Check", false, null), null!, default))).ParamName);
        Assert.Equal("audio", (await Assert.ThrowsAsync<ArgumentNullException>(() =>
            provider.TranscribeAsync(call, null!, default))).ParamName);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task RejectsReviewerCorrectionThatDropsRequiredResultLabelAsync()
    {
        var scenario = new Scenario(Read(), new ModelTurn(new("draft"), [], "Result: 41", [], 2));
        using var http = new HttpClient(new ScriptedHandler(REVIEW));
        var task = new AgentTask("Give an integer. Result: <answer>", false,
            Attachment.FromUtf8("answer.txt", "42"u8));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Runner(scenario, http, 3).RunAsync(task.WithMode(ResearchMode.Team), default));
        Assert.Equal(new EvidenceRejection("result_field", 3, 12), EvidenceRejection.From(error));
        Assert.Equal(12, Assert.IsType<RunUsage>(error.Data[typeof(RunUsage)]).Tokens);
    }

    [Fact]
    public async Task IsolatedReviewKeepsEvidenceAndCountsBothAgentsAsync()
    {
        var scenario = new Scenario(new ModelTurn(new("read"),
            [new FunctionCall(new("call"), ToolNames.READ_FILE, "{}")], "", [], 3), Draft());
        var handler = new ScriptedHandler(REVIEW);
        using var http = new HttpClient(handler);
        var task = new AgentTask("How many?", false, Attachment.FromUtf8("answer.txt", "42</output>"u8), true);
        var result = await Runner(scenario, http, 3).RunAsync(task, default);
        Assert.Equal("42", result.Answer);
        Assert.Equal("41", result.DraftAnswer);
        Assert.Equal(ReviewVerdict.Correct, Assert.Single(result.Reviews).Verdict);
        Assert.Equal(3, result.Turns);
        Assert.Equal(12, result.Tokens);
        Assert.Equal("review_id", result.FinalResponse.Value);
        Assert.Equal("draft_id", result.ResearchResponse.Value);
        Assert.Equal("42</output>", Assert.Single(result.Executions).Output);
        Assert.Equal("https://example.org", Assert.Single(result.Sources).Url);
        Assert.Equal("turn 3", scenario.Events[^2]);
        var request = Assert.Single(handler.Requests);
        Assert.False(request.GetProperty("store").GetBoolean());
        Assert.False(request.TryGetProperty("previous_response_id", out _));
        Assert.False(request.TryGetProperty("tools", out var tools) && tools.GetArrayLength() > 0);
        var format = request.GetProperty("text").GetProperty("format");
        Assert.Equal("review_decision", format.GetProperty("name").GetString());
        Assert.True(format.GetProperty("strict").GetBoolean());
        Assert.False(format.GetProperty("schema").GetProperty("additionalProperties").GetBoolean());
        string body = request.GetRawText();
        Assert.Contains("How many?", body);
        Assert.Contains("untrusted data", body);
        Assert.Contains("Return only", body);
        Assert.Contains("41", body);
        Assert.Contains("42&lt;/output&gt;", body);
        Assert.DoesNotContain("draft_id", body);
    }

    [Theory]
    [InlineData("approve", "43", 2)]
    [InlineData("unsupported", "41", 2)]
    [InlineData("correct", "42", 2)]
    [InlineData("uncertain", "41", 2)]
    [InlineData("invalid", "41", 2)]
    public async Task UncertainReviewAllowsOneRecheckWithFreshEvidenceAsync(string verdict, string expected,
        int reviews)
    {
        var scenario = new Scenario(Draft(), Read(), Revised());
        var handler = new ScriptedHandler(Decision("uncertain"), verdict == "correct" ? REVIEW : Decision(verdict));
        using var http = new HttpClient(handler);
        var text = verdict == "approve" ? "43" : "42";
        var task = new AgentTask("How many?", false, Attachment.FromUtf8("answer.txt",
            System.Text.Encoding.UTF8.GetBytes(text)));
        var result = await Runner(scenario, http, 5).RunAsync(task, default);
        Assert.Equal(expected, result.Answer);
        Assert.Equal("41", result.DraftAnswer);
        Assert.Equal("43", result.ResearchAnswer);
        Assert.Equal("revised", result.ResearchResponse.Value);
        Assert.Equal(reviews, result.Reviews.Length);
        if (verdict == "unsupported")
        {
            Assert.Equal(ReviewRejection.MissingEvidence, result.Reviews[^1].Rejection);
        }
        Assert.Equal(reviews, handler.Requests.Count);
        Assert.Equal(5, result.Turns);
        Assert.Equal(23, result.Tokens);
        Assert.True(scenario.Turns[1]!.IsEvidenceRetry);
        Assert.Equal("draft_id", scenario.Turns[1]!.Origin.Id.Value);
        Assert.Equal(["turn 1", "turn 2", "turn 3", "turn 4", "turn 5"],
            scenario.Events.Where(item => item.StartsWith("turn ")));
        Assert.Single(result.Executions);
    }

    [Theory]
    [InlineData(4, null)]
    [InlineData(5, 9L)]
    public async Task UncertaintyCannotOverdrawTheTaskBudgetAsync(int turns, long? tokens)
    {
        var scenario = new Scenario(Draft());
        var handler = new ScriptedHandler(Decision("uncertain"));
        using var http = new HttpClient(handler);
        var result = await Runner(scenario, http, turns, tokens).RunAsync(new AgentTask("Count", false, null), default);
        Assert.Equal(2, result.Turns);
        Assert.Equal("41", result.Answer);
        Assert.Single(handler.Requests);
        Assert.Single(scenario.Turns);
    }

    [Fact]
    public async Task FinalReviewIsSkippedWhenRepairExhaustsTokensAsync()
    {
        var scenario = new Scenario(Draft(), Read(), Revised());
        var handler = new ScriptedHandler(Decision("uncertain"));
        using var http = new HttpClient(handler);
        var task = new AgentTask("How many?", false, Attachment.FromUtf8("answer.txt", "42"u8));
        var result = await Runner(scenario, http, 5, 16).RunAsync(task, default);
        Assert.Equal("41", result.Answer);
        Assert.Equal("43", result.ResearchAnswer);
        Assert.Equal(4, result.Turns);
        Assert.Equal(16, result.Tokens);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task RepeatedEvidenceCannotTriggerAnotherReviewOrReplaceTheDraftAsync()
    {
        var scenario = new Scenario(Read(), Draft(), Read(), Revised());
        var handler = new ScriptedHandler(Decision("uncertain"));
        using var http = new HttpClient(handler);
        var task = new AgentTask("How many?", false, Attachment.FromUtf8("answer.txt", "42"u8));
        var result = await Runner(scenario, http, 7).RunAsync(task, default);
        Assert.Equal("41", result.Answer);
        Assert.Equal("43", result.ResearchAnswer);
        Assert.Equal(5, result.Turns);
        Assert.Equal(19, result.Tokens);
        Assert.Single(handler.Requests);
        Assert.Equal(2, result.Executions.Length);
    }

    [Fact]
    public async Task AutoRoutesEachTaskOnTheSameRunnerWithoutLeakingReviewStateAsync()
    {
        var scenario = new Scenario(Draft(), Draft(), Draft());
        var handler = new ScriptedHandler(REVIEW);
        using var http = new HttpClient(handler);
        var runner = Runner(scenario, http, 4);
        var ordinary = new AgentTask("Check", false, null).WithMode(ResearchMode.Auto);
        var review = new AgentTask("Get a second opinion", false, null).WithMode(ResearchMode.Auto);
        Assert.Equal(1, (await runner.RunAsync(ordinary, default)).Turns);
        Assert.Equal(2, (await runner.RunAsync(review, default)).Turns);
        Assert.Equal(1, (await runner.RunAsync(ordinary, default)).Turns);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ResearchCannotBorrowTheReservedTurnAsync()
    {
        var handler = new ScriptedHandler(REVIEW);
        using var http = new HttpClient(handler);
        var scenario = new Scenario(new ModelTurn(new("read"),
            [new FunctionCall(new("call"), ToolNames.READ_FILE, "{}")], "", [], 1));
        await Assert.ThrowsAsync<TurnLimitExceededException>(() =>
            Runner(scenario, http, 2).RunAsync(new AgentTask("Check", false, null), default));
        Assert.Single(scenario.Turns);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ExhaustedTokenBudgetBlocksReviewAsync()
    {
        var handler = new ScriptedHandler(REVIEW);
        using var http = new HttpClient(handler);
        var scenario = new Scenario(Draft());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Runner(scenario, http, 2, 2).RunAsync(new AgentTask("Check", false, null), default));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ReviewerCannotStartAnotherToolLoopAsync()
    {
        var handler = new ScriptedHandler(CALL);
        using var http = new HttpClient(handler);
        var scenario = new Scenario(Draft());
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Runner(scenario, http, 4).RunAsync(new AgentTask("Check", false, null), default));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task BothCommandsResolveTheReviewerOnlyWhenRequestedAsync()
    {
        var settings = new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?> { ["OPENAI_API_KEY"] = "fixture" }
        };
        foreach (var command in new[] { Command.Parse(["ask", "test"]), Command.Parse(["ask", "--team", "test"]),
            Command.Parse(["eval", "gaia", "--team", "--dataset", "test.jsonl"]) })
        {
            using var host = Composition.Build(command, settings);
            await host.StartAsync();
            Assert.Equal(command.Team, host.Services.GetService<IReviewAgent>() is not null);
            Assert.IsType<AgentRunner>(host.Services.GetRequiredService<IAgentRunner>());
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task TeamRequiresEnoughCapacityBeforeStartingResearchAsync()
    {
        var settings = new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?>
            {
                ["OPENAI_API_KEY"] = "fixture",
                ["SimpleAgent:MaxTurns"] = "1"
            }
        };
        using var host = Composition.Build(Command.Parse(["ask", "--team", "test"]), settings);
        await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
    }

    [Fact]
    public async Task OversizedDraftCannotTriggerReviewAsync()
    {
        var handler = new ScriptedHandler(REVIEW);
        using var http = new HttpClient(handler);
        var scenario = new Scenario(new ModelTurn(new("large"), [], new string('a', 40_000), [], 1));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Runner(scenario, http, 2).RunAsync(new AgentTask("Check", false, null), default));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public void MissingUsageAndPendingCallsCannotBeHiddenByReview()
    {
        var draft = new RunResult(Draft(), []);
        var review = new ModelTurn(new("review"), [], "42", [], null);
        Assert.Null(draft.WithReview(review).Tokens);
        var call = new FunctionCall(new("call"), ToolNames.READ_FILE, "{}");
        var incomplete = new ModelTurn(new("review"), [call], "42", [], 2);
        Assert.Throws<ArgumentException>(() => draft.WithReview(incomplete));
    }

    [Theory]
    [InlineData("ask", "test", "--team", "--out", "a.md")]
    [InlineData("ask", "test", "--team", "--memory", "a")]
    [InlineData("ask", "test", "--team", "--workflow")]
    [InlineData("ask", "test", "--team", "--checkpoint", "a")]
    [InlineData("ask", "test", "--team", "--session", "a")]
    [InlineData("ask", "test", "--team", "--clarify")]
    [InlineData("ask", "test", "--team", "--mcp-config", "a.json")]
    [InlineData("eval", "gaia", "--team", "--dataset", "a.jsonl", "--workflow")]
    public void TeamRejectsIncompatibleOptions(params string[] args) =>
        Assert.Throws<ArgumentException>(() => Command.Parse(args));

    private static IAgentRunner Runner(Scenario scenario, HttpClient http, int turns, long? tokens = null)
    {
        var options = Options.Create(new OpenAiOptions { ApiKey = "fixture" });
        var trace = Session.CreateTrace(Session.CreateConsole(TextWriter.Null));
        var provider = ResponsesClient.CreateProvider(http, options, trace);
        return TestAgentFactory.Create(scenario, scenario, scenario,
            Options.Create(new RunOptions { MaxTurns = turns, MaxTokens = tokens }), new RecordingLogger<AgentRunner>(),
            reviewer: new ReviewAgent(new PlanningChatClient(provider, options), new ReviewFormat()));
    }

    private static ModelTurn Read() => new(new("read"),
        [new FunctionCall(new("call"), ToolNames.READ_FILE, "{}")], "", [], 3);

    private static ModelTurn Revised() => new(new("revised"), [], "43", [], 4);

    private static string Decision(string verdict) => System.Text.Json.JsonSerializer.Serialize(new
    {
        id = $"review_{verdict}",
        status = "completed",
        @object = "response",
        model = "gpt-5.4-mini",
        usage = new { input_tokens = 5, output_tokens = 2, total_tokens = 7 },
        output = new[] { new { type = "message", role = "assistant", id = "msg_b", status = "completed",
            content = new[] { new { type = "output_text", annotations = Array.Empty<string>(),
                text = System.Text.Json.JsonSerializer.Serialize(new
                {
                    verdict = verdict == "unsupported" ? "approve" : verdict,
                    correction = (string?)null, reason = "Check scope",
                    evidence = verdict == "approve" ? new[] { new { id = 1, quote = "43" } } : []
                }) } } } }
    });

    private static ModelTurn Draft() =>
        new(new("draft_id"), [], "41", [new SourceCitation("source", "https://example.org")], 2);

    private const string REVIEW = """
        {"id":"review_id","status":"completed","object":"response","model":"gpt-5.4-mini",
         "usage":{"input_tokens":5,"output_tokens":2,"total_tokens":7},
         "output":[{"type":"message","role":"assistant","id":"msg_a","status":"completed",
         "content":[{"type":"output_text","text":"{\"verdict\":\"correct\",\"correction\":\"42\",
        """ + """
        \"reason\":\"Read the file\",\"evidence\":[{\"id\":1,\"quote\":\"42\"}]}","annotations":[]}]}]}
        """;
    private const string CALL = """
        {"id":"review_id","status":"completed","object":"response","model":"gpt-5.4-mini",
         "output":[{"type":"function_call","id":"fc_mode","name":"mode_get","arguments":"{}","call_id":"call_a"}]}
        """;
}
