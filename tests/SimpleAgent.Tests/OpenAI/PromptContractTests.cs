using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using SimpleAgent.OpenAI;
using SimpleAgent.Terminal;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "OpenAI")]
public sealed class PromptContractTests
{
    [Theory]
    [InlineData("gpt-5.4-mini", 0, 0, false)]
    [InlineData("gpt-5.4-mini", 1, 0, false)]
    [InlineData("gpt-5.4-mini", 2, 0, true)]
    [InlineData("gpt-5.4-mini", 1, 1, true)]
    [InlineData("other-model", 5, 1, false)]
    public async Task ReservesReasoningForLongerChainsAndCorrectionsOnTheDefaultModelAsync(
        string model, int completed, int pending, bool expected)
    {
        var transport = new ScriptedHandler(Complete("answer", Message("Done")));
        using var http = new HttpClient(transport);
        var options = Options.Create(new OpenAiOptions { ApiKey = "fixture", Model = model });
        var client = new ResponsesClient(http, options, new DiagnosticEvents());
        var task = new AgentTask("Check", false, null).WithTurnBudget(3, completed, pending);
        await client.SendAsync(task, null, default);
        var payload = Assert.Single(transport.Requests);
        Assert.Equal(expected, payload.TryGetProperty("reasoning", out var reasoning));
        if (expected)
        {
            Assert.Equal("low", reasoning.GetProperty("effort").GetString());
        }

        Assert.Equal(1024, payload.GetProperty("max_output_tokens").GetInt32());
        Assert.False(payload.TryGetProperty("parallel_tool_calls", out _));
    }

    [Theory]
    [InlineData("Мальта Backyard Ultra, таймлайн прошлого года")]
    [InlineData("Who won the marathon last year?")]
    public async Task EachChatRequestUsesOneLocalDateAcrossNewYearAsync(string question)
    {
        var clock = new NewYearClock();
        var transport = new ScriptedHandler(Complete("old", Message("Done")), Complete("new", Message("Done")));
        using var host = CreateHost(transport, clock);
        var client = host.Services.GetRequiredService<IModelClient>();
        var task = AgentTask.ForChat(question, [], null);

        await client.SendAsync(task, null, default);
        await client.SendAsync(task, null, default);

        Assert.Equal(2, clock.Reads);
        CheckDate(transport.Requests[0], question, "2026-12-31", 2025);
        CheckDate(transport.Requests[1], question, "2027-01-01", 2026);
    }

    [Fact]
    public async Task ContinuationUsesTheNewDateWithoutRepeatingTheQuestionOrLosingToolOutputAsync()
    {
        var clock = new NewYearClock();
        var transport = new ScriptedHandler(Complete("old", Call("ask", ToolNames.ASK_USER, "{}")),
            Complete("new", Message("Done")));
        using var host = CreateHost(transport, clock);
        var client = host.Services.GetRequiredService<IModelClient>();
        var task = AgentTask.ForChat("Who won last year?", [], null).WithUserClarification(true);
        var turn = await client.SendAsync(task, null, default);
        Assert.Contains("use ask_user", Instructions(transport.Requests[0]));
        var reply = ToolExecution.FromClarification(Assert.Single(turn.Calls), "London");
        await client.SendAsync(task.WithUserClarification(false).WithRemainingTurns(1),
            new ToolContinuation(turn, [reply]), default);

        var final = transport.Requests[1];
        Assert.Equal(2, clock.Reads);
        Assert.Contains("Local date: 2027-01-01.", Instructions(final));
        Assert.Contains("Continue the original task using the user's reply", Instructions(final));
        Assert.Contains("Give the final answer now", Instructions(final));
        Assert.DoesNotContain("use an available reader", Instructions(final));
        Assert.DoesNotContain(ToolNames.ASK_USER, Instructions(final));
        Assert.DoesNotContain(ToolNames.WEB, Instructions(final));
        Assert.DoesNotContain(ToolNames.READ_WEB_PAGE, Instructions(final));
        Assert.Equal("none", final.GetProperty("tool_choice").GetString());
        Assert.Empty(final.GetProperty("tools").EnumerateArray());
        var input = Assert.Single(final.GetProperty("input").EnumerateArray());
        Assert.Equal("function_call_output", input.GetProperty("type").GetString());
        Assert.Equal("London", input.GetProperty("output").GetString());
    }

    [Theory]
    [InlineData(false, true, "Last year?", false, false)]
    [InlineData(true, false, "Find news", true, false)]
    [InlineData(true, true, "Find news", true, true)]
    [InlineData(true, true, "Read https://example.org/page.html", false, true)]
    [InlineData(true, true, "Read https://example.org/data.csv", false, true)]
    public async Task WebGuidanceMatchesTheToolsSentToTheProviderAsync(bool web, bool downloads, string question,
        bool search, bool readers)
    {
        var transport = new ScriptedHandler(Complete("answer", Message("Done")));
        using var host = CreateHost(transport, new NewYearClock());
        var client = host.Services.GetRequiredService<IModelClient>();
        await client.SendAsync(new AgentTask(question, web, null, allowWebDocuments: downloads), null, default);

        var payload = Assert.Single(transport.Requests);
        var tools = payload.GetProperty("tools").EnumerateArray().Select(tool =>
            tool.TryGetProperty("name", out var name) ? name.GetString() : tool.GetProperty("type").GetString())
            .ToArray();
        string instructions = Instructions(payload);
        Assert.Equal(search, tools.Contains(ToolNames.WEB));
        Assert.Equal(search, instructions.Contains(ToolNames.WEB, StringComparison.Ordinal));
        Assert.Equal(search, instructions.Contains("materially different query", StringComparison.Ordinal));
        Assert.Equal(search, payload.TryGetProperty("max_tool_calls", out _));
        Assert.Equal(readers, instructions.Contains($"limit of {AttachmentAllowance.MAX_PAGE_READS} reads per task",
            StringComparison.Ordinal));
        foreach (string reader in new[] { ToolNames.READ_WEB_PAGE, ToolNames.INTERACT_WEB_PAGE,
            ToolNames.OPEN_DOCUMENT, ToolNames.READ_ARCHIVED_PAGE, ToolNames.ENTITY_LOOKUP, ToolNames.ENTITY_PATH })
        {
            Assert.Equal(readers, tools.Contains(reader));
            Assert.Equal(readers, instructions.Contains(reader, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task FinalChatTurnExplainsLastYearWithoutRecommendingAnUnavailableSearchAsync()
    {
        var transport = new ScriptedHandler(Complete("answer", Message("Done")));
        using var host = CreateHost(transport, new NewYearClock());
        var client = host.Services.GetRequiredService<IModelClient>();
        var task = AgentTask.ForChat("Who won last year?", [], null).WithRemainingTurns(1);
        await client.SendAsync(task, null, default);

        var request = Assert.Single(transport.Requests);
        CheckDate(request, task.Question, "2026-12-31", 2025);
        Assert.DoesNotContain("in searches", request.GetProperty("input")[1].GetProperty("content").GetString());
        Assert.Empty(request.GetProperty("tools").EnumerateArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TerminalAndEvaluationKeepTheirFormatsWithoutDesktopDateHintsAsync(bool evaluation)
    {
        const string question = "Who won last year?";
        var clock = new NewYearClock();
        var transport = new ScriptedHandler(Complete("answer", Message("Done")));
        using var host = CreateHost(transport, clock);
        var client = host.Services.GetRequiredService<IModelClient>();
        await client.SendAsync(new AgentTask(question, false, null, answerOnly: evaluation), null, default);

        var payload = Assert.Single(transport.Requests);
        Assert.Equal(0, clock.Reads);
        Assert.Equal(question, payload.GetProperty("input").GetString());
        string instructions = Instructions(payload);
        Assert.DoesNotContain("Local date:", instructions);
        Assert.DoesNotContain("Markdown", instructions);
        Assert.Equal(evaluation, instructions.Contains("only the final answer", StringComparison.Ordinal));
        Assert.Equal(!evaluation, instructions.Contains("plain terminal text", StringComparison.Ordinal));
    }

    private static IHost CreateHost(ScriptedHandler transport, TimeProvider clock)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        AgentHost.Register(builder, true, false, null, () => transport, clock);
        builder.Services.AddSingleton<IResponseProgress>(Session.CreateTrace(Session.CreateConsole(TextWriter.Null)));
        return builder.Build();
    }

    private static string Instructions(JsonElement request) => request.GetProperty("instructions").GetString()!;

    private static void CheckDate(JsonElement request, string question, string date, int year)
    {
        Assert.Contains($"Local date: {date}.", Instructions(request));
        var input = request.GetProperty("input");
        Assert.Equal("user", input[0].GetProperty("role").GetString());
        Assert.Equal(question, input[0].GetProperty("content").GetString());
        Assert.Equal("developer", input[1].GetProperty("role").GetString());
        Assert.Contains($"Last year means {year}.", input[1].GetProperty("content").GetString());
    }
}
