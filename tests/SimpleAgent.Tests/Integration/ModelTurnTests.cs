using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Turns;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class ModelTurnTests
{
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void EmptyIdentifiersCannotEnterAContinuation(string value)
    {
        Assert.Throws<ArgumentException>(() => new ResponseId(value));
        Assert.Throws<ArgumentException>(() => new ToolCallId(value));
    }

    [Theory]
    [InlineData(42, -3)]
    [InlineData(-1, 2)]
    [InlineData(5, 3)]
    [InlineData(8, null)]
    public void InvalidUsageCannotEnterReviewsOrOrdinaryTurns(int? input, int? output)
    {
        var id = new ResponseId("r");
        var decision = new ReviewDecision(ReviewVerdict.Approve, null, "ok", []);
        Assert.Throws<ArgumentException>(() => ModelTurn.FromReview(id, "ok", decision, 7, input, output));
        Assert.Throws<ArgumentException>(() =>
            new ModelTurn(id, [], "ok", [], 7) { OutputTokens = output, InputTokens = input });
    }

    [Fact]
    public void AllowsPartialUsageAndConsistentBreakdowns()
    {
        var id = new ResponseId("r");
        var decision = new ReviewDecision(ReviewVerdict.Approve, null, "ok", []);
        Assert.Equal(4, ModelTurn.FromReview(id, "ok", decision, 7, 3, 4).OutputTokens);
        Assert.Null(ModelTurn.FromReview(id, "ok", decision, null, 3, null).Tokens);
    }

    [Fact]
    public void DuplicateCallIdsCannotBeDispatched()
    {
        var call = new FunctionCall(new ToolCallId("abc"), "calculator", "{}");
        Assert.Throws<ArgumentException>(() => new ModelTurn(new("turn"), [call, call], "", [], 1));
    }

    [Fact]
    public void TurnOwnsItsPendingCallsAndSources()
    {
        List<FunctionCall> calls = [new(new("call"), "read_file", "{}")];
        List<SourceCitation> sources = [new("source", "https://example.org")];
        var turn = new ModelTurn(new("turn"), calls, "", sources, null);
        calls.Clear();
        sources.Clear();

        Assert.Equal("call", Assert.Single(turn.Calls).Id.Value);
        Assert.Equal("source", Assert.Single(turn.Sources).Title);
        Assert.Null(turn.Tokens);
    }
}
