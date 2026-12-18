using System.Text.Json;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.Models.Runs;
using SimpleAgent.OpenAI;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "OpenAI")]
public sealed class ChatEndpointTests
{
    [Fact]
    public async Task TeamRequiresStrictChatSchemaAndRetainsDraftOnMalformedDecisionAsync()
    {
        const string endpoint = "http://localhost:11434/v1/";
        var settings = Options.Create(new OpenAiOptions { Model = "fixture", ChatEndpoint = new(endpoint) });
        var handler = new ChatTransport(endpoint, "local");
        using var http = new HttpClient(handler);
        var command = Command.Parse(["ask", "--team", "Add"]);
        using var host = Composition.Build(command, Configuration(endpoint, null),
            services => services.AddSingleton(sp => ResponsesClient.CreateProvider(http, settings,
                sp.GetRequiredService<IResponseProgress>())));
        await host.StartAsync();
        var runner = host.Services.GetRequiredService<IAgentRunner>();
        var result = await runner.RunAsync(new AgentTask("Add", false, null), default);
        await host.StopAsync();
        Assert.Equal("Five", result.Answer);
        Assert.Equal(ReviewVerdict.Invalid, Assert.Single(result.Reviews).Verdict);
        Assert.Equal(3, result.Turns);
        var format = handler.Requests[2].GetProperty("response_format").GetProperty("json_schema");
        Assert.Equal("review_decision", format.GetProperty("name").GetString());
        Assert.True(format.GetProperty("strict").GetBoolean());
    }

    [Theory]
    [InlineData("http://localhost:11434/v1/", null)]
    [InlineData("https://example.openai.azure.com/openai/v1/", "dedicated")]
    public async Task CompatibleChatReplaysToolResultsWithoutServerStateAsync(string endpoint, string? key)
    {
        var settings = Options.Create(new OpenAiOptions
        {
            Model = "fixture",
            ChatEndpoint = new(endpoint),
            ChatApiKey = key,
            ApiKey = "must-not-leak"
        });
        var handler = new ChatTransport(endpoint, key ?? "local");
        using var http = new HttpClient(handler);
        var command = Command.Parse(["ask", "--plain", "First question"]);
        using var host = Composition.Build(command, Configuration(endpoint, key),
            services => services.AddSingleton(sp => ResponsesClient.CreateProvider(http, settings,
                sp.GetRequiredService<IResponseProgress>())));
        await host.StartAsync();
        try
        {
            var runner = host.Services.GetRequiredService<IAgentRunner>();
            var result = await runner.RunAsync(new AgentTask("First question", true, null), default);
            Assert.Equal(5m, Assert.Single(result.Executions).Calculation!.Value);
            Assert.Equal("Five", result.Answer);
            var messages = handler.Requests[1].GetProperty("messages").EnumerateArray().ToArray();
            Assert.Contains(messages, message => message.GetProperty("role").GetString() == "user");
            Assert.Equal("sum", messages[^2].GetProperty("tool_calls")[0].GetProperty("id").GetString());
            Assert.Equal("sum", messages[^1].GetProperty("tool_call_id").GetString());
            Assert.Contains("5", messages[^1].GetProperty("content").ToString());
            await runner.RunAsync(AgentTask.ForChat("Follow up", [], result.FinalResponse)
                .WithPreviousReview("Revised calculation"), default);
            var history = handler.Requests[2].GetProperty("messages").EnumerateArray().ToArray();
            Assert.Contains(history, message => message.GetProperty("role").GetString() == "assistant"
                && message.GetRawText().Contains("Revised calculation", StringComparison.Ordinal));
            Assert.Contains("First question", handler.Requests[2].GetRawText());
            await runner.RunAsync(new AgentTask("Independent", false, null), default);
            Assert.DoesNotContain("First question", handler.Requests[3].GetRawText());
            var provider = host.Services.GetRequiredService<Microsoft.Extensions.AI.IChatClient>();
            var planner = new PlanRunner(new PlanningChatClient(provider, settings), Options.Create(new RunOptions()));
            Assert.Equal("Five", await planner.PlanAsync("Plan this work", default));
            Assert.DoesNotContain("First question", handler.Requests[4].GetRawText());
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Theory]
    [InlineData("http://remote.example/v1/", "key")]
    [InlineData("https://remote.example/v1/", null)]
    [InlineData("https://secret@remote.example/v1/", "key")]
    [InlineData("http://localhost:11434/v1/?key=x", "key")]
    [InlineData("http://localhost:11434/v1", null)]
    public async Task InvalidEndpointFailsAtStartupAsync(string endpoint, string? key)
    {
        using var host = Composition.Build(Command.Parse(["ask", "Hello"]), Configuration(endpoint, key));
        await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
    }

    [Fact]
    public void NamedResearchCannotSaveAnInMemoryContinuation()
    {
        using var host = Composition.Build(Command.Parse(["ask", "--session", "sample", "Hello"]),
            Configuration("http://localhost:11434/v1/", null));
        Assert.Throws<InvalidOperationException>(() => host.Services.GetRequiredService<ITaskSession>());
    }

    private static MemoryConfigurationSource Configuration(string endpoint, string? key) => new()
    {
        InitialData = new Dictionary<string, string?>
        {
            ["SimpleAgent:Model"] = "fixture",
            ["SimpleAgent:ChatEndpoint"] = endpoint,
            ["SimpleAgent:ChatApiKey"] = key
        }
    };
}
