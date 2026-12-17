using SimpleAgent.Hosting;
using Xunit;

namespace SimpleAgent.Tests;

public sealed class CodexProtocolTests
{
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
