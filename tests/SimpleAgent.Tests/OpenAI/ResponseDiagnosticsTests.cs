using System.Text.Json;
using Microsoft.Extensions.Options;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Turns;
using SimpleAgent.OpenAI;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "OpenAI")]
public sealed class ResponseDiagnosticsTests
{
    [Theory]
    [InlineData("\"name\":\"read\",\"name\":\"calc\"")]
    [InlineData("\"name\":\"read\",\"arguments\":\"{ }\"")]
    public async Task RejectsAmbiguousCallsBeforeDispatchAsync(string fields)
    {
        string payload = $$"""
            {"type":"response.completed","response":{"id":"r","output":[
            {"type":"function_call","call_id":"c",{{fields}},"arguments":"{}"}],
            "usage":{"total_tokens":7}
            }
            }
            """;
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "data: " + payload.ReplaceLineEndings("") + "\n\n"));
        var reader = new ResponsesStreamReader(new DiagnosticEvents(), new ResponseParser(false));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadStreamAsync(stream, default));
        Assert.Equal(7, Assert.IsType<FailedUsage>(error.Data[typeof(FailedUsage)]).Total);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CountsEachSearchOnceAcrossCompletionEventsAsync(bool repeated)
    {
        var search = new { type = "web_search_call", id = "ws", status = "completed" };
        var done = new { type = "response.output_item.done", item = search };
        string progress = "data: {\"type\":\"response.web_search_call.completed\",\"item_id\":\"ws\"}\n\n"
            + $"data: {JsonSerializer.Serialize(done)}\n\n";
        var other = new { type = "web_search_call", id = "other", status = "failed" };
        string tail = repeated ? Complete("r", search, other, Message("ok")) : Complete("r", other, Message("ok"));
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(progress + progress + tail));
        var reader = new ResponsesStreamReader(new DiagnosticEvents(), new ResponseParser(false));
        var turn = await reader.ReadStreamAsync(stream, default);
        Assert.Equal(2, turn.SearchStatuses.Length);
        Assert.Contains("completed", turn.SearchStatuses);
        Assert.Contains("failed", turn.SearchStatuses);
        Assert.Equal(7, turn.Tokens);
    }

    [Theory]
    [InlineData("in_progress", "ws", 0)]
    [InlineData("searching", "ws", 0)]
    [InlineData("completed", "ws", 1)]
    [InlineData("completed", null, 1)]
    public async Task ChargesOnlyConfirmedSearchesBeforeEndOfStreamAsync(string phase, string? id, int count)
    {
        var frame = new { type = "response.web_search_call." + phase, item_id = id };
        string data = $"data: {JsonSerializer.Serialize(frame)}\n\n";
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(data + data + "data: [DONE]\n\n"));
        var reader = new ResponsesStreamReader(new DiagnosticEvents(), new ResponseParser(false));
        var error = await Assert.ThrowsAsync<EndOfStreamException>(() => reader.ReadStreamAsync(stream, default));
        var usage = error.Data[typeof(FailedUsage)] as FailedUsage;
        Assert.Equal(count, usage?.Searches ?? 0);
        Assert.Null(usage?.Total);
    }

    [Fact]
    public async Task RejectedResponseReconcilesPartialOutputAndSearchErrorsAsync()
    {
        var item = new { type = "web_search_call", id = "ws", status = "incomplete" };
        var done = new { type = "response.output_item.done", item };
        var receipt = new { type = "web_search_call", id = "other", status = "completed" };
        var terminal = new
        {
            type = "response.failed",
            response = new { output = new[] { receipt, receipt }, usage = new { total_tokens = 13 } }
        };
        string data = $"data: {JsonSerializer.Serialize(done)}\n\ndata: {JsonSerializer.Serialize(terminal)}\n\n";
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(data));
        var reader = new ResponsesStreamReader(new DiagnosticEvents(), new ResponseParser(false));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadStreamAsync(stream, default));
        var usage = Assert.IsType<FailedUsage>(error.Data[typeof(FailedUsage)]);
        Assert.Equal(2, usage.Searches);
        Assert.Equal(1, usage.SearchErrors);
        Assert.Equal(13, usage.Total);
    }

    [Fact]
    public async Task AnonymousItemsAreNotChargedAgainInTerminalOutputAsync()
    {
        var item = new { type = "web_search_call", status = "completed" };
        var done = new { type = "response.output_item.done", item };
        string frame = $"data: {JsonSerializer.Serialize(done)}\n\n";
        string data = frame + frame + Complete("r", item, item, Message("ok"));
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(data));
        var reader = new ResponsesStreamReader(new DiagnosticEvents(), new ResponseParser(false));
        var turn = await reader.ReadStreamAsync(stream, default);
        Assert.Equal(2, turn.SearchStatuses.Length);
    }

    [Theory]
    [InlineData(-5, 1, 1)]
    [InlineData(2, 3, 1)]
    [InlineData(4, 3, 0)]
    public void InvalidBreakdownsCannotBecomeTotalOnlyUsage(int input, int output, int total)
    {
        var response = JsonSerializer.SerializeToElement(new
        {
            id = "turn",
            output = new[] { new { type = "message", content = new[] { new { type = "output_text", text = "ok" } } } },
            usage = new { total_tokens = total, input_tokens = input, output_tokens = output }
        });
        Assert.Throws<InvalidDataException>(() => new ResponseParser(false).Parse(response, []));
        var error = new InvalidDataException();
        ResponseUsage.Attach(error, response, []);
        Assert.Null(Assert.IsType<FailedUsage>(error.Data[typeof(FailedUsage)]).Total);
    }

    [Theory]
    [InlineData("""{"usage":{"total_tokens":999,"total_tokens":7}}""")]
    [InlineData("""{"usage":{"total_tokens":7},"usage":{"total_tokens":999}}""")]
    public void AmbiguousCountersAreUnchargeable(string text)
    {
        using var document = JsonDocument.Parse(text);
        Assert.False(ResponseUsage.Read(document.RootElement).CanCharge);
    }

    [Theory]
    [InlineData("""{"document":"one","document":"two"}""")]
    [InlineData("""{"args":{"x":1,"x":2}}""")]
    public void AmbiguousArgumentsReachToolValidationUnmodified(string json)
    {
        var call = new FunctionCall(new ToolCallId("x"), "read", json);
        var turn = new ModelTurn(new ResponseId("r"), [call], "", [], 7);
        var response = ResearchTurn.ToResponse(turn);
        Assert.Equal(call, Assert.Single(ResearchTurn.FromResponse(response, false).Calls));
    }

    [Fact]
    public void InvalidChargesCannotReplenishThePlanningBudget()
    {
        var budget = new SimpleAgent.Logic.TokenBudget(7);
        Assert.Throws<InvalidDataException>(() => budget.Record(new TokenUsage(null, null, -3)));
        Assert.Throws<InvalidDataException>(() => budget.Record(new TokenUsage(5, 3, 7)));
        budget.Record(new TokenUsage(null, null, 7));
        Assert.False(budget.HasCapacity);
    }

    [Fact]
    public async Task DiagnosticStreamDescribesTheRequestAndUsageWithoutDumpingTransportPayloadsAsync()
    {
        var transport = new ScriptedHandler(Complete("diagnostic", Message("visible-answer")));
        using var http = new HttpClient(transport);
        var events = new DiagnosticEvents();
        var client = new ResponsesClient(http, Options.Create(new OpenAiOptions { ApiKey = "fixture-secret" }), events);

        await client.SendAsync(new AgentTask("fixture-question", false, null), null, default);

        Assert.Contains("calculator", events.Entries["HTTP request"]);
        Assert.DoesNotContain("web_search", events.Entries["HTTP request"]);
        Assert.Contains("200", events.Entries["HTTP response"]);
        Assert.Contains("response.completed", events.Entries["Stream events"]);
        Assert.Contains("Total: 7", events.Entries["Token usage"]);
        Assert.Contains("Input: unreported", events.Entries["Token usage"]);
        string trace = string.Join("\n", events.Entries.Values);
        Assert.DoesNotContain("fixture-secret", trace);
        Assert.DoesNotContain("fixture-question", trace);
        Assert.DoesNotContain("visible-answer", trace);
    }

    [Theory]
    [InlineData("response.completed")]
    [InlineData("response.incomplete")]
    [InlineData("response.failed")]
    public async Task TerminalTraceIncludesReportedUsageEvenWhenTheTurnFailsAsync(string terminal)
    {
        var response = new
        {
            id = "turn-1",
            output = new[] { Message("ok") },
            incomplete_details = new { reason = "max_output_tokens" },
            usage = new
            {
                input_tokens = 20,
                output_tokens = 9,
                total_tokens = 29,
                input_tokens_details = new { cached_tokens = 8 },
                output_tokens_details = new { reasoning_tokens = 3 }
            }
        };
        string stream = "data: " + JsonSerializer.Serialize(new { type = terminal, response }) + "\n\n";
        using var http = new HttpClient(new ScriptedHandler(stream));
        var events = new DiagnosticEvents();
        var client = new ResponsesClient(http, Options.Create(new OpenAiOptions { ApiKey = "fixture-secret" }), events);
        var task = client.SendAsync(new AgentTask("fixture-question", false, null), null, default);
        if (terminal == "response.completed")
        {
            Assert.Equal(29, (await task).Tokens);
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => task);
            Assert.Equal(new FailedUsage(29, 20, 9), error.Data[typeof(FailedUsage)]);
        }

        string usage = events.Entries["Token usage"];
        Assert.Contains("Input: 20 · Output: 9 · Total: 29", usage);
        Assert.Contains("Cached input: 8", usage);
        Assert.Contains("Reasoning tokens in output: 3", usage);
    }

    [Theory]
    [InlineData("null", "Usage unreported")]
    [InlineData("{\"input_tokens\":8}", "Input: 8 · Output: unreported · Total: unreported")]
    public async Task UnreportedUsageIsDistinctFromZeroAsync(string usageJson, string expected)
    {
        string stream = Complete("turn", Message("ok")).Replace("{\"total_tokens\":7}", usageJson);
        using var http = new HttpClient(new ScriptedHandler(stream));
        var events = new DiagnosticEvents();
        var client = new ResponsesClient(http, Options.Create(new OpenAiOptions { ApiKey = "fixture-secret" }), events);

        var turn = await client.SendAsync(new AgentTask("fixture-question", false, null), null, default);

        Assert.Null(turn.Tokens);
        Assert.Contains(expected, events.Entries["Token usage"]);
    }
}
