using SimpleAgent.Hosting;
using Xunit;

namespace SimpleAgent.Tests;

public sealed class CodexChatTests
{
    [Theory]
    [InlineData("""{"data":[],"nextCursor":"next"}""")]
    [InlineData("""{"data":[{"model":null,"displayName":"M","isDefault":false}]}""")]
    [InlineData("""{"data":[{"model":"b","displayName":" ","isDefault":false}]}""")]
    [InlineData("""{"data":[{"model":"a","displayName":"Duplicate","isDefault":false}]}""")]
    public async Task BrokenModelPagesCannotPublishAPartialCatalogAsync(string page)
    {
        const string first = """
            {"id":1,"result":{"data":[{"model":"a","displayName":"A","isDefault":true}],"nextCursor":"next"}}
            """;
        var input = first + "\n{\"id\":2,\"result\":" + page + "}";
        using var chat = new CodexChat(new StringReader(input), TextWriter.Null);
        await Assert.ThrowsAsync<InvalidDataException>(() => chat.ModelsAsync(default));
    }

    [Fact]
    public void ProtocolMethodNamesRemainCompatible()
    {
        Assert.Equal("account/logout", CodexProtocol.LOGOUT);
        Assert.Equal("model/list", CodexProtocol.LIST_MODELS);
        Assert.Equal("account/rateLimits/read", CodexProtocol.READ_LIMITS);
        Assert.Equal("thread/start", CodexProtocol.START_THREAD);
        Assert.Equal("thread/resume", CodexProtocol.RESUME_THREAD);
        Assert.Equal("account/read", CodexProtocol.READ_ACCOUNT);
        Assert.Equal("initialize", CodexProtocol.INITIALIZE);
    }

    [Theory]
    [InlineData(3, 19, 3, true, null)]
    [InlineData(3, -1, 3, true, null)]
    [InlineData(-1, null, 3, true, null)]
    [InlineData(10, 4, 9, true, null)]
    [InlineData(10, null, 12, false, null)]
    [InlineData(10, 4, 10, false, 4)]
    [InlineData(10, 4, 12, false, 6)]
    public async Task ResumedUsageBaselineAsync(int first, int? last, int next, bool invalid, int? charge)
    {
        static string Update(int total, int? last) => System.Text.Json.JsonSerializer.Serialize(new
        {
            method = "thread/tokenUsage/updated",
            @params = new
            {
                tokenUsage = new
                {
                    total = new { totalTokens = total },
                    last = last.HasValue ? new { totalTokens = last.Value } : null
                }
            }
        });
        var input = string.Join("\n", Update(first, last), Update(next, 1),
            """{"method":"turn/completed","params":{"turn":{"status":"completed"}}}""");
        using var protocol = new CodexProtocol(new StringReader(input), TextWriter.Null);
        protocol.BeginTurn(true);
        if (invalid)
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => protocol.ReceiveAsync(null, null, default));
        }
        else
        {
            await protocol.ReceiveAsync(null, null, default);
        }
        Assert.Equal((long?)charge, protocol.Tokens);
    }

    [Fact]
    public async Task CancellingInitializationEndsTheUnderlyingReadAsync()
    {
        using var reader = new PendingLineReader();
        using var protocol = new CodexProtocol(reader, TextWriter.Null);
        using var source = new CancellationTokenSource();
        var pending = protocol.InitializeAsync(source.Token);
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(source.Token, reader.Token);
        Assert.True(reader.Finished);
    }

    [Fact]
    public async Task LoginMatchesTheAcknowledgedAttemptEvenWhenEventsArriveEarlyAsync()
    {
        const string input = """
            {"id":1,"result":{}}
            {"id":2,"result":{"account":null}}
            {"method":"account/login/completed","params":{"loginId":"stale","success":false}}
            {"method":"account/login/completed","params":{"loginId":"active","success":true}}
            {"id":3,"result":{"loginId":"active","authUrl":"https://example.org/"}}
            {"id":4,"result":{"account":{"type":"chatgpt","email":"a@example.org","planType":"plus"}}}
            """;
        using var chat = new CodexChat(new StringReader(input), TextWriter.Null, _ => { });
        await chat.LoginAsync(default);
        Assert.Equal("a@example.org", chat.Account);
    }

    [Fact]
    public async Task ForeignLoginCannotAuthorizeThePendingAttemptAsync()
    {
        const string input = """
            {"id":1,"result":{}}
            {"id":2,"result":{"account":null}}
            {"id":3,"result":{"loginId":"active","authUrl":"https://example.org/"}}
            {"method":"account/login/completed","params":{"loginId":"other","success":true}}
            {"method":"account/login/completed","params":{"loginId":"active","success":false}}
            """;
        using var chat = new CodexChat(new StringReader(input), TextWriter.Null, _ => { });
        await Assert.ThrowsAsync<InvalidOperationException>(() => chat.LoginAsync(default));
        Assert.Null(chat.Account);
    }

    [Fact]
    public async Task ForeignAndStaleMessagesCannotCompleteTheActiveTurnAsync()
    {
        const string input = """
            {"id":1,"result":{}}
            {"id":2,"result":{"account":{"type":"chatgpt","email":"a@example.org","planType":"plus"}}}
            {"id":3,"result":{"thread":{"id":"a"}}}
            {"method":"item/completed","params":{"threadId":"b","turnId":"t","item":{"type":"webSearch"}}}
            {"method":"item/completed","params":{"turnId":"old","item":{"type":"agentMessage","text":"old"}}}
            {"method":"turn/completed","params":{"turn":{"id":"old","status":"completed"}}}
            {"method":"thread/tokenUsage/updated","params":{"turnId":"t","tokenUsage":{"total":{"totalTokens":7}}}}
            {"method":"item/completed","params":{"turnId":"t","item":{"type":"agentMessage","text":"ok"}}}
            {"id":4,"result":{"turn":{"id":"t"}}}
            {"method":"thread/tokenUsage/updated","params":{"turnId":"x","tokenUsage":{"total":{"totalTokens":1}}}}
            {"method":"item/completed","params":{"turnId":"x","item":{"type":"agentMessage","text":"stale"}}}
            {"method":"turn/completed","params":{"threadId":"a","turn":{"id":"t","status":"completed"}}}
            """;
        using var chat = new CodexChat(new StringReader(input), TextWriter.Null);
        Assert.Equal("ok", await chat.SendAsync("test", default));
        Assert.Equal(0, chat.Searches);
        Assert.Equal(7, chat.Tokens);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("unowned-thread")]
    public async Task FreshThreadsChargeTheFullFirstTotalAsync(string? previous)
    {
        const string input = """
            {"id":1,"result":{}}
            {"id":2,"result":{"account":{"type":"chatgpt","email":"a@example.org","planType":"plus"}}}
            {"id":3,"result":{"thread":{"id":"a"}}}
            {"id":4,"result":{}}
            {"method":"thread/tokenUsage/updated","params":{"tokenUsage":{"total":{"totalTokens":7}}}}
            {"method":"item/completed","params":{"item":{"type":"agentMessage","text":"ok"}}}
            {"method":"turn/completed","params":{"turn":{"status":"completed"}}}
            """;
        using var output = new StringWriter();
        using var chat = new CodexChat(new StringReader(input), output);
        Assert.Equal("ok", await chat.SendAsync("test", default, persist: true, previous: previous));
        Assert.Contains("thread/start", output.ToString());
        Assert.Equal(7, chat.Tokens);
    }

    [Fact]
    public async Task ReusesThreadAndReturnsFinalTextAsync()
    {
        using var output = new StringWriter();
        using var chat = new CodexChat(new StringReader("""
            {"id":1,"result":{}}
            {"id":2,"result":{"account":{"type":"chatgpt","email":"a@example.org","planType":"plus"}}}
            {"id":3,"result":{"thread":{"id":"abc"}}}
            {"id":4,"result":{}}
            {"method":"item/completed","params":{"item":{"type":"reasoning"}}}
            {"method":"item/completed","params":{"item":{"type":"agentMessage","text":"Hello"}}}
            {"method":"turn/completed","params":{"turn":{"status":"completed"}}}
            {"id":5,"result":{"account":{"type":"chatgpt","email":"a@example.org","planType":"plus"}}}
            {"id":6,"result":{}}
            {"method":"item/completed","params":{"item":{"type":"agentMessage","text":"Yes"}}}
            {"method":"turn/completed","params":{"turn":{"status":"completed"}}}
            """), output);
        Assert.Equal("Hello", await chat.SendAsync("Hi", CancellationToken.None));
        Assert.Equal("Yes", await chat.SendAsync("Remember?", CancellationToken.None, "second-model", "high"));
        var lines = output.ToString().Split(Environment.NewLine);
        Assert.Single(lines, line => line.Contains("thread/start"));
        Assert.Single(lines, line => line.Contains("turn/start") && line.Contains("\"effort\":\"high\""));
        Assert.Single(lines, line => line.Contains("turn/start") && line.Contains("\"model\":\"second-model\""));
        Assert.Equal(2, lines.Count(line => line.Contains("\"threadId\":\"abc\"")));
    }

    [Fact]
    public async Task BrowserLoginWaitsForCompletionAndChecksAccountAsync()
    {
        Uri? opened = null;
        using var output = new StringWriter();
        using var chat = new CodexChat(new StringReader("""
            {"id":1,"result":{}}
            {"id":2,"result":{"account":null}}
            {"id":3,"result":{"type":"chatgpt","authUrl":"https://chatgpt.com/login"}}
            {"method":"account/updated","params":{}}
            {"method":"account/login/completed","params":{"success":true}}
            {"id":4,"result":{"account":{"type":"chatgpt","email":"a@example.org","planType":"plus"}}}
            """), output, url => opened = url);
        Assert.Equal("a@example.org · plus", await chat.LoginAsync(CancellationToken.None));
        Assert.Equal("https://chatgpt.com/login", opened?.AbsoluteUri);
        Assert.Contains("account/login/start", output.ToString());
    }

    [Fact]
    public async Task SilentCheckDoesNotLaunchBrowserAsync()
    {
        using var output = new StringWriter();
        using var chat = new CodexChat(new StringReader("""
            {"id":1,"result":{}}
            {"id":2,"result":{"account":null}}
            """), output, _ => Assert.Fail("Unexpected browser launch"));
        Assert.Null(await chat.CheckAccountAsync(CancellationToken.None));
        Assert.DoesNotContain("account/login/start", output.ToString());
    }

    [Fact]
    public async Task LogoutClearsAccountAndPlanAsync()
    {
        using var output = new StringWriter();
        using var chat = new CodexChat(new StringReader("""
            {"id":1,"result":{}}
            {"id":2,"result":{"account":{"type":"chatgpt","email":"a@example.org","planType":"plus"}}}
            {"id":3,"result":{"account":{"type":"chatgpt","email":"a@example.org","planType":"plus"}}}
            {"id":4,"result":{}}
            """), output);
        await chat.CheckAccountAsync(CancellationToken.None);
        Assert.Equal("plus", chat.Plan);
        Assert.Equal("a@example.org", chat.Account);
        await chat.LogoutAsync(CancellationToken.None);
        Assert.Contains("account/logout", output.ToString());
        Assert.Null(chat.Account);
        Assert.Null(chat.Plan);
    }

    [Fact]
    public async Task ModelsFollowPaginationAndSkipHiddenEntriesAsync()
    {
        using var output = new StringWriter();
        using var chat = new CodexChat(new StringReader("""
            {"id":1,"result":{}}
            {"id":2,"result":{"account":null}}
            {"id":3,"result":{"data":[{"hidden":true}],"nextCursor":"more"}}
            {"id":4,"result":{"data":[{"model":"abc","displayName":"ABC","isDefault":true,
            """ + """
            "defaultReasoningEffort":"low","supportedReasoningEfforts":[{"reasoningEffort":"low"},
            """ + """
            {"reasoningEffort":"high"}]}]}}
            """), output);
        await chat.CheckAccountAsync(CancellationToken.None);
        var model = Assert.Single(await chat.ModelsAsync(CancellationToken.None));
        Assert.Equal("abc", model.Id);
        Assert.Equal("low", model.DefaultEffort);
        Assert.Equal(new[] { "low", "high" }, model.Efforts);
        Assert.Contains("\"cursor\":\"more\"", output.ToString());
    }

    [Fact]
    public async Task ReportsRemainingQuotaAndHandlesMissingWindowsAsync()
    {
        using var output = new StringWriter();
        using var chat = new CodexChat(new StringReader("""
            {"id":1,"result":{}}
            {"id":2,"result":{"account":null}}
            {"id":3,"result":{"rateLimits":{"primary":{"usedPercent":7,"windowDurationMins":300,"resetsAt":100},
            "secondary":{"usedPercent":100,"windowDurationMins":10080}}}}
            {"id":4,"result":{"rateLimits":{"primary":null,"secondary":{"usedPercent":0}}}}
            {"id":5,"result":{"rateLimits":{}}}
            """.Replace(",\n", ",").Replace(",\r\n", ",")), output);
        await chat.CheckAccountAsync(CancellationToken.None);
        var limits = await chat.LimitsAsync(CancellationToken.None);
        Assert.Equal(new ChatLimit(300, 93, DateTimeOffset.FromUnixTimeSeconds(100)), limits[0]);
        Assert.Equal(new ChatLimit(10080, 0, null), limits[1]);
        Assert.Equal(100, Assert.Single(await chat.LimitsAsync(CancellationToken.None)).Remaining);
        Assert.Empty(await chat.LimitsAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("""{"id":2,"result":{"account":{"type":"apiKey"}}}""")]
    [InlineData("""{"id":2,"error":{"message":"Unavailable"}}""")]
    public async Task RejectsUnavailableSubscriptionBeforeSendingAsync(string response)
    {
        using var output = new StringWriter();
        using var chat = new CodexChat(new StringReader("{\"id\":1,\"result\":{}}\n" + response), output);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            chat.SendAsync("private message", CancellationToken.None));
        Assert.DoesNotContain("private message", output.ToString());
    }
}
