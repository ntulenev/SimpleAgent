using System.Text.Json;
using Microsoft.Extensions.Options;
using SimpleAgent.Models.Runs;
using SimpleAgent.OpenAI;
using Xunit;

namespace SimpleAgent.Tests;

public sealed partial class RunTests
{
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
            id = "turn-1", output = new[] { Message("ok") }, incomplete_details = new { reason = "max_output_tokens" },
            usage = new
            {
                input_tokens = 20, output_tokens = 9, total_tokens = 29,
                input_tokens_details = new { cached_tokens = 8 }, output_tokens_details = new { reasoning_tokens = 3 }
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
            await Assert.ThrowsAsync<InvalidDataException>(() => task);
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

    private sealed class DiagnosticEvents : IResponseProgress, IResponseDiagnostics
    {
        public void Detail(string name, string detail) { }
        public void Trace(string name, string description) => Entries.Add(name, description);
        internal Dictionary<string, string> Entries { get; } = [];
    }
}
