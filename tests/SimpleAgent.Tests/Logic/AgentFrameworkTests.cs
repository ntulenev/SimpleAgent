using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using SimpleAgent.Logic;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using SimpleAgent.Terminal;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Logic")]
public sealed class AgentFrameworkTests
{
    [Fact]
    public async Task OverlappingRunsWithTheSameCallIdKeepIndependentSessionsAsync()
    {
        var ask = new FunctionCall(new("same"), ToolNames.ASK_USER, """{"question":"Which year?"}""");
        var read = new FunctionCall(new("same"), ToolNames.READ_FILE, "{}");
        var scenario = new Scenario(new ModelTurn(new("first"), [ask], "", [], 1),
            new ModelTurn(new("second"), [read], "", [], 2),
            new ModelTurn(new("secondDone"), [], "file", [], 3),
            new ModelTurn(new("firstDone"), [], "year", [], 4));
        var runner = scenario.CreateRunner(2);
        using var input = new PendingInput();
        using var deadline = new CancellationTokenSource(_inputTimeout);
        var first = runner.RunAsync(new AgentTask("Resolve year", false, null), deadline.Token, null,
            new ConsoleClarification(input, TextWriter.Null));
        await input.Started.Task.WaitAsync(deadline.Token);

        var second = await runner.RunAsync(new AgentTask("Read", false, Attachment.FromUtf8("b.txt", "B"u8)),
            deadline.Token);
        input.Reply("2024");
        var resumed = await first;

        Assert.Equal("B", Assert.Single(second.Executions).Output);
        Assert.Equal("2024", Assert.Single(resumed.Executions).Output);
        Assert.Equal("second", scenario.Turns[2]!.Origin.Id.Value);
        Assert.Equal("first", scenario.Turns[3]!.Origin.Id.Value);
        Assert.Equal("secondDone", second.FinalResponse.Value);
        Assert.Equal("firstDone", resumed.FinalResponse.Value);
        Assert.Equal(2, resumed.Turns);
        Assert.Equal(2, second.Turns);
    }

    [Fact]
    public async Task UnexpectedInvocationFailuresStopTheBatchAndPropagateUnchangedAsync()
    {
        var read = new FunctionCall(new("a"), ToolNames.READ_FILE, "{}");
        var later = new FunctionCall(new("b"), ToolNames.READ_FILE, "{}");
        var scenario = new Scenario(new ModelTurn(new("first"), [read, later], "", [], 1));
        var failure = new IOException("Observer disconnected");
        scenario.AfterTool = () => throw failure;

        var thrown = await Assert.ThrowsAsync<IOException>(() => scenario.CreateRunner(3).RunAsync(
            new AgentTask("Read", false, Attachment.FromUtf8("a.txt", "A"u8)), default));

        Assert.Same(failure, thrown);
        Assert.Single(scenario.Turns);
        Assert.DoesNotContain("start b", scenario.Events);
    }

    [Fact]
    public async Task AgentEmitsAnOpenTelemetrySpanWithoutMessageOrToolPayloadsAsync()
    {
        using var parent = new Activity("test").Start();
        var spans = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "SimpleAgent" or "SimpleAgent.Operations",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.TraceId == parent.TraceId)
                {
                    spans.Enqueue(activity);
                }
            }
        };
        ActivitySource.AddActivityListener(listener);
        var read = new FunctionCall(new("a"), ToolNames.READ_FILE, """{"note":"private-argument"}""");
        var scenario = new Scenario(new ModelTurn(new("first"), [read], "", [], 1),
            new ModelTurn(new("last"), [], "private-answer", [], 2));

        await scenario.CreateRunner(2).RunAsync(
            new AgentTask("private-question", false, Attachment.FromUtf8("a.txt", "private-file"u8)), default);

        Assert.Contains(spans, span => span.GetTagItem("gen_ai.operation.name") as string == "invoke_agent");
        Assert.Single(spans, span => span.OperationName == "research.run");
        var tool = Assert.Single(spans, span => span.OperationName == "tool.invoke");
        Assert.Equal(ToolNames.READ_FILE, tool.GetTagItem("agent.tool"));
        Assert.Equal("completed", tool.GetTagItem("agent.outcome"));
        Assert.Contains(spans, s => s.OperationName == "model.request" && s.GetTagItem("agent.turn") is 2);
        Assert.Equal(2, spans.Count(span => span.OperationName == "model.request"));
        foreach (var span in spans)
        {
            var tags = span.TagObjects.Concat(span.Events.SelectMany(item => item.Tags));
            Assert.DoesNotContain(tags, tag => tag.Value?.ToString()?.Contains("private-") == true);
        }
    }

    [Fact]
    public async Task HarnessResumesTheSessionAndAggregatesUsageAcrossProviderRecoveryAsync()
    {
        var scenario = new Scenario(new ModelTurn(new("failed"), [], "", [], 2, ["failed"]),
            new ModelTurn(new("recovered"), [], "done", [], 3));
        var task = new AgentTask("Search", true, null);
        await using var run = new RunContext(task, scenario, scenario, scenario,
            new RunToolDispatcher(scenario, null, null), 3);
        var chat = new RunChatClient(run);
        var agent = ResearchRunner.CreateHarness(chat, 3);
        using var telemetry = agent.GetService<OpenTelemetryAgent>();
        using var pipeline = agent.GetService<IChatClient>();
        Assert.NotNull(telemetry);
        Assert.False(telemetry.EnableSensitiveData);
        var options = Assert.IsType<ChatClientAgentOptions>(agent.GetService<ChatClientAgentOptions>());
        Assert.Empty(options.AIContextProviders ?? []);
        Assert.Empty(options.ChatOptions?.Tools ?? []);
        Assert.True(string.IsNullOrEmpty(options.ChatOptions?.Instructions));
        Assert.Equal(3, agent.GetService<FunctionInvokingChatClient>()!.MaximumIterationsPerRequest);
        var session = await agent.CreateSessionAsync();
        var response = await agent.RunAsync(task.Question, session);

        Assert.Equal("done", response.Text);
        Assert.Equal("recovered", response.ResponseId);
        Assert.IsType<RunResult>(Assert.Single(response.Messages).RawRepresentation);
        Assert.Equal(5, response.Usage!.TotalTokenCount);
        Assert.Equal(2, scenario.Turns.Count);
        Assert.True(scenario.Turns[1]!.IsSearchRetry);
        Assert.Empty(agent.GetService<FunctionInvokingChatClient>()!.AdditionalTools!);
    }

    [Fact]
    public async Task RecoveryCannotSwitchConversationsOrInjectAnotherQuestionAsync()
    {
        var scenario = new Scenario(new ModelTurn(new("failed"), [], "", [], 2, ["failed"]));
        var task = new AgentTask("Search", true, null);
        await using var run = new RunContext(task, scenario, scenario, scenario,
            new RunToolDispatcher(scenario, null, null), 3);
        using var chat = new RunChatClient(run);
        var first = await chat.GetResponseAsync(task.Question);
        Assert.IsType<ToolContinuation>(Assert.Single(first.Messages).RawRepresentation);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            chat.GetResponseAsync([], new ChatOptions { ConversationId = "foreign" }));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            chat.GetResponseAsync(task.Question, new ChatOptions { ConversationId = first.ConversationId }));
        Assert.Single(scenario.Turns);
    }

    [Fact]
    public async Task SearchAndEvidenceRecoveryShareOneRequestBudgetAndPreserveToolResultsAsync()
    {
        var responses = new ScriptedHandler(
            Complete("search", new { type = "web_search_call", status = "failed" }),
            Complete("miss", Call("wrong", ToolNames.TABLE_READ,
                """{"sheet":"CSV","range":"B2","bottom_right":true}""")),
            Complete("guess", Message("wrong")),
            Complete("fix", Call("correct", ToolNames.TABLE_READ,
                """{"sheet":"CSV","range":"B3","bottom_right":true}""")),
            Complete("final", Message("T99")));
        using var session = new Session(responses, maxTurns: 5);
        var file = Attachment.FromSheets("rack.csv", [new("CSV", [["Shelf", "Tag"], ["A", "wrong"], ["B", "T99"]])]);

        var result = await session.Runner.RunAsync(new AgentTask("Last tag?", true, file), default);

        Assert.Equal("T99", result.Answer);
        Assert.Equal(5, result.Turns);
        Assert.Equal(35L, result.Tokens);
        Assert.Equal(["wrong", "correct"], result.Executions.Select(item => item.Call.Id.Value));
        Assert.True(result.Executions[^1].Checkpoint!.Verified);
        Assert.Equal(["search", "miss", "guess", "fix"],
            responses.Requests.Skip(1).Select(request => request.GetProperty("previous_response_id").GetString()));
        foreach (var index in new[] { 1, 3 })
        {
            var input = Assert.Single(responses.Requests[index].GetProperty("input").EnumerateArray());
            Assert.Equal("developer", input.GetProperty("role").GetString());
        }
        Assert.Empty(responses.Requests[^1].GetProperty("tools").EnumerateArray());
    }

    [Fact]
    public async Task StreamingAdapterReturnsOneValidatedProviderTurnAsync()
    {
        var scenario = new Scenario(new ModelTurn(new("final"), [], "done", [], 3));
        var task = new AgentTask("Read", false, null);
        await using var run = new RunContext(task, scenario, scenario, scenario,
            new RunToolDispatcher(scenario, null, null), 1);
        using var chat = new RunChatClient(run);
        var response = await chat.GetStreamingResponseAsync(task.Question).ToChatResponseAsync();
        Assert.Equal("done", response.Text);
        Assert.Equal("final", response.ConversationId);
        Assert.Equal(3, response.Usage!.TotalTokenCount);
        Assert.Single(scenario.Turns);
    }

    [Fact]
    public async Task AdapterRejectsForeignConversationAndCallIdsBeforeSendingAnotherRequestAsync()
    {
        var call = new FunctionCall(new("expected"), ToolNames.READ_FILE, "{}");
        var scenario = new Scenario(new ModelTurn(new("origin"), [call], "", [], 1));
        var task = new AgentTask("Read", false, Attachment.FromUtf8("a.txt", "A"u8));
        await using var run = new RunContext(task, scenario, scenario, scenario,
            new RunToolDispatcher(scenario, null, null), 2);
        using var chat = new RunChatClient(run);
        await Assert.ThrowsAsync<InvalidDataException>(() => chat.GetResponseAsync("Another question"));
        var response = await chat.GetResponseAsync(task.Question);
        var result = new FunctionResultContent("wrong", "A") { RawRepresentation = ToolExecution.FromText(call, "A") };
        var message = new ChatMessage(ChatRole.Tool, [result]);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            chat.GetResponseAsync(message, new ChatOptions { ConversationId = "foreign" }));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            chat.GetResponseAsync(message, new ChatOptions { ConversationId = response.ConversationId }));

        Assert.Single(scenario.Turns);
        Assert.Null(run.History.Last);
    }

    private static readonly TimeSpan _inputTimeout = TimeSpan.FromSeconds(10);
}
