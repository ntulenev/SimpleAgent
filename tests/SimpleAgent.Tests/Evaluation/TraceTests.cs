using System.Net.Http.Headers;
using AutonomousPilot;
using Xunit;

namespace SimpleAgent.Tests;

public sealed class TraceTests : IDisposable
{
    [Fact]
    public async Task ReplaysOnlyTheExactSequenceIncludingToolOutputsAsync()
    {
        var sender = new ScriptedHandler("event one", "event two");
        using var recording = new TraceTransport(_directory.FullName, sender);
        using var client = Client(recording);
        await SendAsync(client, """{"input":"read"}""");
        await SendAsync(client, """{"output":"17"}""");
        recording.Complete(_directory.FullName, new { accepted = true });
        Assert.DoesNotContain("private-header", File.ReadAllText(Path.Combine(_directory.FullName, "responses.json")));
        using var trace = new TraceTransport(_directory.FullName, null);
        using var replay = Client(trace);
        Assert.Equal("event one", await SendAsync(replay, """{"input":"read"}"""));
        Assert.Equal("event two", await SendAsync(replay, """{"output":"17"}"""));
        trace.Complete(Output(), new { accepted = true });
        Assert.Throws<InvalidDataException>(() => trace.Complete(Output(), new { accepted = false }));
        await Assert.ThrowsAsync<InvalidDataException>(() => SendAsync(replay, "{}"));
        using var changed = new TraceTransport(_directory.FullName, null);
        using var alternate = Client(changed);
        Assert.Throws<InvalidDataException>(() => changed.Complete(Output(), new { accepted = true }));
        await SendAsync(alternate, """{"input":"read"}""");
        await Assert.ThrowsAsync<InvalidDataException>(() => SendAsync(alternate, """{"output":"18"}"""));
        Assert.Throws<InvalidDataException>(() => changed.Complete(Output(), new { accepted = true }));
        Assert.Equal(2, sender.Requests.Count);
    }

    [Fact]
    public async Task FasterParallelBranchWaitsForItsOwnFrameAsync()
    {
        var sender = new ScriptedHandler("west response", "east response");
        using var recording = new TraceTransport(_directory.FullName, sender);
        using var client = Client(recording);
        await SendAsync(client, """{"input":"west"}""");
        await SendAsync(client, """{"input":"east"}""");
        recording.Complete(_directory.FullName, new { accepted = true });
        using var trace = new TraceTransport(_directory.FullName, null, parallel: true);
        using var replay = Client(trace);
        var east = SendAsync(replay, """{"input":"east"}""");
        Assert.False(east.IsCompleted);
        Assert.Equal("west response", await SendAsync(replay, """{"input":"west"}"""));
        Assert.Equal("east response", await east);
        trace.Complete(Output(), new { accepted = true });
        using var serial = new TraceTransport(_directory.FullName, null);
        using var alternate = Client(serial);
        await Assert.ThrowsAsync<InvalidDataException>(() => SendAsync(alternate, """{"input":"east"}"""));
        using var changed = new TraceTransport(_directory.FullName, null, parallel: true);
        using var divergent = Client(changed);
        var waiting = SendAsync(divergent, """{"input":"east"}""");
        await Assert.ThrowsAsync<InvalidDataException>(() => SendAsync(divergent, """{"input":"other"}"""));
        await Assert.ThrowsAsync<InvalidDataException>(() => waiting);
        Assert.Throws<InvalidDataException>(() => changed.Complete(Output(), new { accepted = true }));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task RescoringAnEarlierSuccessRequiresSameAnswerAndToolsAsync(bool same, bool allowed)
    {
        using var recording = new TraceTransport(_directory.FullName, new ScriptedHandler("draft", "repair"));
        using var client = Client(recording);
        await SendAsync(client, "{}");
        await SendAsync(client, """{"input":"repair"}""");
        recording.Complete(_directory.FullName, new { reason = (string?)null, answer = "yes", tools = new[] { "a" } });
        using var trace = new TraceTransport(_directory.FullName, null);
        using var replay = Client(trace);
        await SendAsync(replay, "{}");
        void Rescore() => trace.Complete(Output(), new { answer = "yes", tools = new[] { same ? "a" : "b" } }, true);
        if (allowed)
        {
            Rescore();
        }
        else
        {
            Assert.Throws<InvalidDataException>(Rescore);
        }
    }

    [Theory]
    [InlineData("result_field", true)]
    [InlineData("source_lines", true)]
    [InlineData("calculation", false)]
    [InlineData(null, false)]
    public async Task RescoringOnlyAllowsVerifiedCorrectionsToEarlierCitationFailuresAsync(string? reason, bool allowed)
    {
        var sender = new ScriptedHandler("draft", "repair");
        using var recording = new TraceTransport(_directory.FullName, sender);
        using var client = Client(recording);
        await SendAsync(client, "{}");
        await SendAsync(client, """{"input":"repair"}""");
        recording.Complete(_directory.FullName, new { reason });
        using var trace = new TraceTransport(_directory.FullName, null);
        using var replay = Client(trace);
        await SendAsync(replay, "{}");
        Assert.Throws<InvalidDataException>(() => trace.Complete(Output(), new { accepted = true }));
        void Rescore() => trace.Complete(Output(), new { accepted = true }, verifiedCorrection: true);
        if (allowed)
        {
            Rescore();
        }
        else
        {
            Assert.Throws<InvalidDataException>(Rescore);
        }
        using var other = new TraceTransport(_directory.FullName, null);
        using var divergent = Client(other);
        await Assert.ThrowsAsync<InvalidDataException>(() => SendAsync(divergent, """{"input":"changed"}"""));
        Assert.Throws<InvalidDataException>(() => other.Complete(Output(), new { accepted = true }, true));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public async Task RepeatsAnExplicitOverloadOnlyOnceWithinTheOriginalBudgetAsync(int allowance, bool twice)
    {
        const string busy = "data: {\"type\":\"error\",\"error\":{\"code\":\"server_is_overloaded\"}}\n\n";
        var transport = new ScriptedHandler(busy, twice ? busy : "ok");
        using var recording = new TraceTransport(_directory.FullName, transport);
        using var retry = new OverloadRetry(new SimpleAgent.Evaluation.EvaluationBudget(allowance, recording), true);
        using var client = Client(retry);
        if (allowance == 1)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => SendAsync(client, "{}"));
            Assert.Single(transport.Requests);
            return;
        }
        Assert.Equal(twice ? busy : "ok", await SendAsync(client, "{}"));
        Assert.Equal(2, transport.Requests.Count);
        recording.Complete(_directory.FullName, new { accepted = !twice });
        using var playback = new TraceTransport(_directory.FullName, null);
        Assert.True(playback.RetryEnabled);
        using var replay = Client(new OverloadRetry(playback, true));
        Assert.Equal(twice ? busy : "ok", await SendAsync(replay, "{}"));
        playback.Complete(Output(), new { accepted = !twice });
    }

    [Theory]
    [InlineData("data: {\"type\":\"response.output_item.done\"}\n\ndata: {\"type\":\"error\"," +
        "\"error\":{\"code\":\"server_is_overloaded\"}}\n\n")]
    [InlineData("data: {\"type\":\"error\",\"error\":{\"code\":\"expired_secret_key\"}}\n\n")]
    [InlineData("data: {\"type\":\"error\"," +
        "\"error\":{\"code\":\"server_is_overloaded\",\"headers\":{\"retry-after\":\"90\"}}}\n\n")]
    public async Task RefusesToRetryPartialOutputOrOtherFailuresAsync(string body)
    {
        var sender = new ScriptedHandler(body);
        using var client = Client(new OverloadRetry(sender, true));
        Assert.Equal(body, await SendAsync(client, "{}"));
        Assert.Single(sender.Requests);
    }

    [Fact]
    public async Task ATransportFailureIsRecordedAndReplayedWithoutAnotherSendAsync()
    {
        var sender = new ScriptedHandler { Respond = _ => throw new HttpRequestException("offline") };
        using var recording = new TraceTransport(_directory.FullName, sender);
        using var client = Client(new OverloadRetry(recording, true));
        await Assert.ThrowsAsync<HttpRequestException>(() => SendAsync(client, "{}"));
        recording.Complete(_directory.FullName, new { failure = "transport" });
        using var playback = new TraceTransport(_directory.FullName, null);
        using var replay = Client(playback);
        await Assert.ThrowsAsync<HttpRequestException>(() => SendAsync(replay, "{}"));
        playback.Complete(Output(), new { failure = "transport" });
        Assert.Single(sender.Requests);
    }

    [Fact]
    public void ResumeKeepsTheOriginalInputsAndNeverRepeatsStartedSlots()
    {
        var root = Output();
        File.WriteAllText(Path.Combine(root, "round.json"), "{}");
        var sample = StabilitySuite.Cases[0];
        var inputs = sample.WriteFiles(Directory.CreateDirectory(Path.Combine(root, sample.Id)).FullName);
        using (RoundJournal.Open(root, false, "example", ["single"], [sample]))
        {
            Assert.Throws<IOException>(() => RoundJournal.Open(root, true, "example", ["single"], [sample]));
        }
        using (RoundJournal.Open(root, true, "example", ["single"], [sample]))
        {
            string store = Path.Combine(root, "sample-single");
            Assert.Null(RoundJournal.Restore(store, sample.Id, "single"));
            Directory.CreateDirectory(store);
            Assert.Contains("Interrupted", RoundJournal.Restore(store, sample.Id, "single"));
            var row = System.Text.Json.JsonSerializer.Serialize(new { sample.Id, Mode = "single" });
            RoundJournal.Save(store, row);
            Assert.Equal(row, RoundJournal.Restore(store, sample.Id, "single"));
            Assert.Throws<InvalidDataException>(() => RoundJournal.Restore(store, sample.Id, "other"));
        }
        File.AppendAllText(inputs[0], "changed");
        Assert.Throws<InvalidDataException>(() => RoundJournal.Open(root, true, "example", ["single"], [sample]));
    }

    private string Output() => _directory.CreateSubdirectory(Guid.NewGuid().ToString()).FullName;

    private static HttpClient Client(HttpMessageHandler handler)
    {
        var client = new HttpClient(handler, disposeHandler: false);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "private-header");
        return client;
    }

    private static async Task<string> SendAsync(HttpClient client, string body)
    {
        using var content = new StringContent(body);
        using var response = await client.PostAsync("https://api.openai.com/v1/responses", content);
        return await response.Content.ReadAsStringAsync();
    }

    public void Dispose() => _directory.Delete(true);

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
}
