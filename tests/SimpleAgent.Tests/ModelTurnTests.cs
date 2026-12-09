using SimpleAgent.Models.Turns;
using Xunit;

namespace SimpleAgent.Tests;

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
