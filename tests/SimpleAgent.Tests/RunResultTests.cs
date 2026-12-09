using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using Xunit;

namespace SimpleAgent.Tests;

public sealed class RunResultTests
{
    [Fact]
    public void DerivesTotalsAndEvidenceFromEveryCompletedTurn()
    {
        var call = new FunctionCall(new("call"), ToolNames.READ_FILE, "{}");
        var firstSource = new SourceCitation("First", "https://example.org/1");
        var secondSource = new SourceCitation("Second", "https://example.org/2");
        var first = new ModelTurn(new("first"), [call], "", [firstSource], int.MaxValue);
        var final = new ModelTurn(new("last"), [], "answer", [firstSource, secondSource], 1);
        var output = ToolExecution.FromText(call, "text");
        List<ToolContinuation> history = [new(first, [output])];

        var result = new RunResult(final, history);
        history.Clear();

        Assert.Equal(2, result.Turns);
        Assert.Equal((long)int.MaxValue + 1, result.Tokens);
        Assert.Same(output, Assert.Single(result.Executions));
        Assert.Equal<SourceCitation>([firstSource, secondSource], result.Sources);
        Assert.Equal("answer", result.Answer);
    }

    [Fact]
    public void AResponseWithPendingWorkCannotFinishARun()
    {
        var pending = new FunctionCall(new("call"), ToolNames.CALCULATOR, "{}");
        var turn = new ModelTurn(new("response"), [pending], "draft", [], null);
        Assert.Throws<ArgumentException>(() => new RunResult(turn, []));
    }
}
