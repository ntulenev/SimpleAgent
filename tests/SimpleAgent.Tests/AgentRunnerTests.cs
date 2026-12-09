using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Logic;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using Xunit;

namespace SimpleAgent.Tests;

public sealed class AgentRunnerTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    public void InvalidBudgetsFailBeforeAnyModelOrToolRuns(int limit)
    {
        var scenario = new Scenario();
        Assert.Throws<ArgumentOutOfRangeException>(() => scenario.CreateRunner(limit));
        Assert.Empty(scenario.Turns);
    }

    [Fact]
    public async Task ResumesTheRightTurnAndReturnsEvidenceEvenWhenUsageIsMissingAsync()
    {
        var source = new SourceCitation("Source", "https://example.org/");
        var read = new FunctionCall(new("call"), ToolNames.READ_FILE, "{}");
        var first = new ModelTurn(new("first"), [read], "draft", [source], null);
        var final = new ModelTurn(new("second"), [], "answer", [source], 17);
        var scenario = new Scenario(first, final);
        var task = new AgentTask("Summarize", false, Attachment.FromUtf8("input.txt", "hello"u8));

        RunResult result = await scenario.CreateRunner(2).RunAsync(task, default);

        Assert.Collection(scenario.Turns, item => Assert.Null(item), item =>
        {
            Assert.Equal(first.Id, item!.Origin.Id);
            Assert.Equal("hello", Assert.Single(item.Outputs).Output);
        });
        Assert.Equal("answer", result.Answer);
        Assert.Equal(2, result.Turns);
        Assert.Null(result.Tokens);
        Assert.Equal(source, Assert.Single(result.Sources));
        Assert.Equal(read, Assert.Single(result.Executions).Call);
        Assert.Equal(["turn 1", "first", "start call", "end call", "turn 2", "second"], scenario.Events);
    }

    [Fact]
    public async Task CancellationBetweenCallsStopsDispatchAndContinuationAsync()
    {
        var calls = new[] { new FunctionCall(new("a"), ToolNames.READ_FILE, "{}"),
            new FunctionCall(new("b"), ToolNames.READ_FILE, "{}") };
        var scenario = new Scenario(new ModelTurn(new("first"), calls, "", [], 1));
        using var cancel = new CancellationTokenSource();
        scenario.AfterTool = cancel.Cancel;
        var task = new AgentTask("Read", false, Attachment.FromUtf8("input.txt", []));
        var runner = scenario.CreateRunner(2);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(task, cancel.Token));
        Assert.Single(scenario.Turns);
        Assert.DoesNotContain("start b", scenario.Events);
    }

    private sealed class Scenario : IModelClient, ILocalTools, IRunObserver
    {
        internal Scenario(params ModelTurn[] responses) => _responses = responses;

        internal AgentRunner CreateRunner(int limit) => new(this, this, this,
            Options.Create(new RunOptions { MaxTurns = limit }), new RecordingLogger<AgentRunner>());

        public Task<ModelTurn> SendAsync(AgentTask task, ToolContinuation? continuation, CancellationToken token)
        {
            Turns.Add(continuation);
            return Task.FromResult(_responses[Turns.Count - 1]);
        }

        public ToolExecution Execute(FunctionCall call, Attachment? attachment) =>
            ToolExecution.FromText(call, attachment!.Content);

        public void ModelStarted(int turn) => Events.Add($"turn {turn}");
        public void ModelFinished(ModelTurn response) => Events.Add(response.Id.Value);
        public void ToolStarted(FunctionCall call) => Events.Add($"start {call.Id.Value}");

        public void ToolFinished(ToolExecution result)
        {
            Events.Add($"end {result.Call.Id.Value}");
            AfterTool?.Invoke();
        }

        internal List<ToolContinuation?> Turns { get; } = [];
        internal List<string> Events { get; } = [];
        internal Action? AfterTool { get; set; }
        private readonly ModelTurn[] _responses;
    }
}
