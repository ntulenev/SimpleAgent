using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using SimpleAgent.OpenAI;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "OpenAI")]
public sealed class ResearchWindowTests
{
    [Fact]
    public void MeasuresVisibleInputWithoutInventingProviderCapacity()
    {
        var trace = new DiagnosticEvents();
        var options = new ChatOptions { ConversationId = "provider", MaxOutputTokens = 100 };
        ResearchWindow.Fit([new(ChatRole.User, "Hello")], options, null, trace);
        var budget = Assert.IsType<ContextBudget>(trace.Budget);
        Assert.True(budget.RemoteHistory);
        Assert.True(budget.Input > 0);
        Assert.Equal(budget.Input + 100, budget.Required);
        Assert.Null(budget.Fraction);
        Assert.Null(budget.Remaining);
    }

    [Fact]
    public void ReportsEvictionsAndOverflowBeforeFailure()
    {
        var trace = new DiagnosticEvents();
        var options = new ChatOptions { MaxOutputTokens = 100 };
        List<ChatMessage> history =
        [
            new(ChatRole.User, "old"), new(ChatRole.Assistant, new string('a', 1000)), new(ChatRole.User, "goal")
        ];
        ResearchWindow.Fit(history, options, 120, trace);
        var budget = Assert.IsType<ContextBudget>(trace.Budget);
        Assert.Equal(2, budget.Removed);
        Assert.Equal(120 - budget.Required, budget.Remaining);
        Assert.Equal(budget.Required / 120d, budget.Fraction);
        Assert.Throws<InvalidOperationException>(() => ResearchWindow.Fit(history, options, 90, trace));
        Assert.True(trace.Budget?.Remaining < 0);
    }

    [Fact]
    public void FocusesInsideOneLongLine()
    {
        string padding = string.Concat(Enumerable.Repeat(" unrelated ", 1000));
        string text = "Header " + padding + " Elm Quay 17 " + padding + "Footer";
        string output = ResearchWindow.Excerpt(text, "Elm Quay", 128);
        Assert.StartsWith("Header", output);
        Assert.Contains("Elm Quay 17", output);
        Assert.EndsWith("Footer", output);
    }

    [Fact]
    public void CompactionKeepsGoalAndLastBatchTogether()
    {
        var large = string.Concat(Enumerable.Repeat("very long data ", 400));
        List<ChatMessage> history =
        [
            new(ChatRole.User, "prior task"), new(ChatRole.Assistant, large),
            new(ChatRole.User, "current question"), new(ChatRole.System, "guidance"),
            new(ChatRole.Assistant, [new FunctionCallContent("old", "reader")]),
            new(ChatRole.Tool, [new FunctionResultContent("old", large)]),
            new(ChatRole.Assistant, [new FunctionCallContent("a", "reader"), new FunctionCallContent("b", "reader")]),
            new(ChatRole.Tool, [new FunctionResultContent("a", "a1"), new FunctionResultContent("b", "b1")]),
            new(ChatRole.User, [new DataContent(new byte[] { 1, 2 }, "image/jpeg")])
        ];
        var expected = history.Skip(2).Take(2).Concat(history.TakeLast(3)).ToArray();
        ResearchWindow.Fit(history, new ChatOptions { MaxOutputTokens = 100 }, 400, new DiagnosticEvents());
        Assert.Equal(expected, history);
    }

    [Fact]
    public void RemovesOnlyTheOldestCompleteTaskWhenThatIsEnough()
    {
        List<ChatMessage> history = [new(ChatRole.User, "first"),
            new(ChatRole.Assistant, string.Concat(Enumerable.Repeat("old ", 500))),
            new(ChatRole.User, "second"), new(ChatRole.Assistant, "keep"), new(ChatRole.User, "third")];
        ResearchWindow.Fit(history, new ChatOptions(), 120, new DiagnosticEvents());
        Assert.Equal(["second", "keep", "third"], history.Select(m => m.Text));
    }

    [Fact]
    public async Task OversizeGoalIsRejectedBeforeTransportAsync()
    {
        var scripted = new ScriptedHandler();
        using var http = new HttpClient(scripted);
        var client = new ResponsesClient(http,
            Options.Create(new OpenAiOptions { ApiKey = "fixture", ResearchContextTokens = 2048 }),
            new DiagnosticEvents());
        string question = string.Concat(Enumerable.Repeat("huge question ", 3000));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.SendAsync(new AgentTask(question, false, null), null, default));
        Assert.Contains("ResearchContextTokens", error.Message);
        Assert.Empty(scripted.Requests);
    }

    [Fact]
    public async Task OnlyTheProviderCopyIsCondensedAndTheRelevantLineSurvivesAsync()
    {
        var scripted = new ScriptedHandler(ResponseFrames.Complete("done", ResponseFrames.Message("17")));
        using var http = new HttpClient(scripted);
        var client = new ResponsesClient(http,
            Options.Create(new OpenAiOptions { ApiKey = "fixture", MaxToolResultTokens = 128 }),
            new DiagnosticEvents());
        var call = new FunctionCall(new("call"), "read_file", "{}");
        var turn = new ModelTurn(new("prev"), [call], "", [], 10);
        string filler = string.Concat(Enumerable.Repeat("unrelated line\n", 500));
        string original = "Heading\n" + filler + "Elm Quay crates = 17\n" + filler + "Footer";
        var result = ToolExecution.FromText(call, original);
        await client.SendAsync(new AgentTask("Elm Quay crates", false, null), new(turn, [result]), default);
        var request = Assert.Single(scripted.Requests);
        Assert.Equal("prev", request.GetProperty("previous_response_id").GetString());
        var output = request.GetProperty("input")[0].GetProperty("output").GetString();
        Assert.NotNull(output);
        Assert.StartsWith("Heading", output);
        Assert.Contains("excerpt", output);
        Assert.Contains("Elm Quay crates = 17", output);
        Assert.EndsWith("Footer", output);
        Assert.True(output.Length < original.Length);
        Assert.Equal(original, result.Output);
    }

    [Theory]
    [InlineData("AutoCompactPercent", "-1")]
    [InlineData("AutoCompactPercent", "101")]
    [InlineData("PlanContextTokens", "8191")]
    [InlineData("MaxExternalTools", "0")]
    [InlineData("ResearchContextTokens", "2047")]
    [InlineData("MaxToolResultTokens", "127")]
    public async Task BadLimitsFailBeforeTheFirstQuestionAsync(string key, string value)
    {
        using var host = Composition.Build(Command.Parse(["ask", "Hello"]), new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?>
            {
                ["OPENAI_API_KEY"] = "unused",
                ["SimpleAgent:" + key] = value
            }
        });
        await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
    }

    [Fact]
    public async Task UnselectedExternalFunctionsCannotExecuteAsync()
    {
        var remote = new RecordingExternalTools("hidden");
        var selected = new ExternalToolDefinition("find_invoice", "Retrieve invoices",
            "{}")
        { RequiresApproval = true };
        var task = new AgentTask("Find invoice", false, null).WithExternalTools([.. remote.Definitions, selected]);
        var call = new FunctionCall(new("hidden"), "hidden", "{}");
        var scenario = new Scenario(new ModelTurn(new("a"), [call], "", [], 1));
        await using var run = new RunContext(task, scenario, scenario, scenario,
            new RunToolDispatcher(scenario, remote, null), 3, maxExternalTools: 1);
        var (turn, _) = await run.RequestAsync(default);
        Assert.Same(selected, Assert.Single(turn.ExternalTools).Value);
        Assert.Contains("calculator", turn.Tools);
        Assert.DoesNotContain("hidden", turn.Tools);
        Assert.Contains("hidden", task.Tools);
        Assert.NotNull((await run.ExecuteAsync(turn, call, default)).Error);
        Assert.Empty(remote.Calls);
        Assert.Throws<ArgumentException>(() => turn.RestrictExternalTools(["hidden"]));
    }
}
