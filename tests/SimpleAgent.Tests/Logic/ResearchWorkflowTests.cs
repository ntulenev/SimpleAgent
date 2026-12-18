using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Logic")]
public sealed class ResearchWorkflowTests
{
    [Fact]
    public async Task VerifiedFileAnswerFinishesWithoutExtraModelRequestsAsync()
    {
        var scenario = new Scenario(Read(), Answer());
        var result = await Runner(scenario, 2).RunAsync(TaskWithFile(), default);
        Assert.Equal("42", result.Answer);
        Assert.Equal(2, result.Turns);
        Assert.Equal("42", Assert.Single(result.Executions).Output);
    }

    [Fact]
    public async Task OneRepairUsesTheSameHistoryAndRemainingTurnsAsync()
    {
        var scenario = new Scenario(new ModelTurn(new("unsupported"), [], "guess", [], 4), Read(), Answer());
        var result = await Runner(scenario, 3).RunAsync(TaskWithFile(), default);
        Assert.Equal(3, result.Turns);
        Assert.Equal(9, result.Tokens);
        Assert.True(scenario.Turns[1]!.IsEvidenceRetry);
        Assert.Equal("unsupported", scenario.Turns[1]!.Origin.Id.Value);
        Assert.Equal("42", result.Answer);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(6, 2)]
    public async Task MissingEvidenceIsRejectedAfterAtMostOneRepairAsync(int turns, int requests)
    {
        var scenario = new Scenario(Answer(), Answer());
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Runner(scenario, turns).RunAsync(TaskWithFile(), default));
        var usage = Assert.IsType<RunUsage>(error.Data[typeof(RunUsage)]);
        Assert.Equal(requests, usage.Turns);
        Assert.Equal(2 * requests, usage.Tokens);
        Assert.Equal(requests, scenario.Turns.Count);
    }

    [Fact]
    public async Task RepairCannotExecuteExternalWritesAsync()
    {
        var remote = new RecordingExternalTools("send");
        var task = TaskWithFile().WithExternalTools(remote.Definitions);
        var call = new FunctionCall(new("call"), "send", "{}");
        var scenario = new Scenario(Answer(), new ModelTurn(new("bad"), [call], "", [], 1), Answer());
        await Assert.ThrowsAsync<InvalidDataException>(() => Runner(scenario, 3).RunAsync(task, default, remote));
        Assert.Empty(remote.Calls);
    }

    [Fact]
    public async Task SharedUsageBudgetStopsRepairBeforeAnotherProviderCallAsync()
    {
        var scenario = new Scenario(Answer());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Runner(scenario, 5, 1)
            .RunAsync(TaskWithFile(), default));
        Assert.Single(scenario.Turns);
    }

    [Fact]
    public async Task CitationIsEvidenceForResearchButNotForAFileAsync()
    {
        var reply = new ModelTurn(new("r"), [], "42", [new SourceCitation("source", "https://example.org")], 1);
        var result = await Runner(new Scenario(reply), 1).RunAsync(new AgentTask("Why?", true, null), default);
        Assert.Single(result.Sources);
        await Assert.ThrowsAsync<InvalidDataException>(() => Runner(new Scenario(reply), 1)
            .RunAsync(TaskWithFile(), default));
    }

    [Fact]
    public void WorkflowSelectionIsExplicitAndRejectsPrematureExport()
    {
        Assert.True(Command.Parse(["ask", "--workflow", "test"]).Workflow);
        Assert.True(Command.Parse(["eval", "gaia", "--workflow", "--dataset", "test.jsonl"]).Workflow);
        Assert.False(Command.Parse(["ask", "test"]).Workflow);
        Assert.Throws<ArgumentException>(() => Command.Parse(["ask", "--workflow", "--out", "summary.md", "test"]));
    }

    private static IAgentRunner Runner(Scenario scenario, int turns, long? tokens = null) =>
        TestAgentFactory.Create(scenario, scenario, scenario, Options.Create(new RunOptions
        {
            UseWorkflow = true,
            MaxTurns = turns,
            MaxTokens = tokens
        }), new RecordingLogger<AgentRunner>());

    private static AgentTask TaskWithFile() =>
        new("Read", false, Attachment.FromUtf8("answer.txt", "42"u8));

    private static ModelTurn Read() =>
        new(new("read"), [new FunctionCall(new("id"), ToolNames.READ_FILE, "{}")], "", [], 3);

    private static ModelTurn Answer() => new(new("answer"), [], "42", [], 2);
}
