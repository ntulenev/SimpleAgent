using SimpleAgent.Hosting;
using Xunit;

namespace SimpleAgent.Tests;

public sealed class CodexProtocolTests
{
    [Theory]
    [InlineData("""{"method":"item/completed","params":{"item":{"text":"answer","text":"read"}}}""")]
    [InlineData("""{"id":1,"id":2,"result":{}}""")]
    public async Task RejectsAmbiguousMessagesBeforeAcknowledgementAsync(string line)
    {
        using var protocol = new CodexProtocol(new StringReader(line), TextWriter.Null);
        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() =>
            protocol.CallAsync(CodexProtocol.START_TURN, new { }, default));
    }

    [Fact]
    public async Task DuplicateUsageCannotReplaceOrReuseAnEarlierCountAsync()
    {
        const string input = """
            {"method":"thread/tokenUsage/updated","params":{"tokenUsage":{"total":{"totalTokens":5}}}}
            {"method":"thread/tokenUsage/updated","params":{"tokenUsage":{"total":{"totalTokens":200,"totalTokens":7}}}}
            """;
        using var protocol = new CodexProtocol(new StringReader(input), TextWriter.Null);
        protocol.BeginTurn(false);
        var error = await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() =>
            protocol.ReceiveAsync(null, null, default));
        Assert.Null(protocol.Tokens);
        Assert.True(error.Data.Contains(typeof(SimpleAgent.Models.Runs.FailedUsage)));
    }

    [Fact]
    public async Task EarlyEventsSurviveTheTurnAcknowledgementInOrderAsync()
    {
        const string input = """
            {"method":"item/completed","params":{"item":{"type":"agentMessage","text":"ok"}}}
            {"method":"turn/completed","params":{"turn":{"status":"completed"}}}
            {"id":1,"result":{}}
            """;
        using var protocol = new CodexProtocol(new StringReader(input), new StringWriter());
        protocol.BeginTurn(false);
        await protocol.CallAsync("turn/start", new { }, default);
        var item = await protocol.ReceiveAsync(null, null, default);
        Assert.Equal("ok", item.GetProperty("params").GetProperty("item").GetProperty("text").GetString());
        var turn = await protocol.ReceiveAsync(null, null, default);
        Assert.Equal("turn/completed", turn.GetProperty("method").GetString());
        await Assert.ThrowsAsync<IOException>(() => protocol.ReceiveAsync(null, null, default));
    }

    [Fact]
    public async Task EventsCannotMaskAnAcknowledgementErrorAsync()
    {
        const string input = """
            {"method":"turn/completed","params":{"turn":{"status":"completed"}}}
            {"id":1,"error":{"message":"rejected"}}
            """;
        using var protocol = new CodexProtocol(new StringReader(input), new StringWriter());
        await Assert.ThrowsAsync<InvalidOperationException>(() => protocol.CallAsync("turn/start", new { }, default));
    }
}
