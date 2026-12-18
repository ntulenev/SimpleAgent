using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.OpenAI;
using SimpleAgent.Terminal;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class PlanningTests
{
    [Fact]
    public async Task NativePlannerOffersOnlyPlanningToolsAndKeepsHistoryLocalAsync()
    {
        var command = Command.Parse(["plan", "Design a release"]);
        Assert.True(command.Plan);
        Assert.False(command.Web);
        var handler = new ScriptedHandler(MODE_CALL, FINAL_ANSWER);
        using var http = new HttpClient(handler);
        var planner = CreatePlanner(http, 2);
        Assert.Equal("Draft, test, deploy.", await planner.PlanAsync(command.Question, default));
        Assert.Equal(2, handler.Requests.Count);
        var request = handler.Requests[0];
        var next = handler.Requests[1];
        Assert.False(next.TryGetProperty("tools", out var tools) && tools.GetArrayLength() > 0);
        Assert.False(next.GetProperty("store").GetBoolean());
        Assert.False(next.TryGetProperty("previous_response_id", out _));
        Assert.Contains("function_call_output", next.GetProperty("input").GetRawText());
        Assert.Contains("plan", next.GetProperty("input").GetRawText());
        Assert.False(request.GetProperty("store").GetBoolean());
        Assert.False(request.TryGetProperty("previous_response_id", out _));
        Assert.Equal(4096, request.GetProperty("max_output_tokens").GetInt32());
        var names = request.GetProperty("tools").EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString()!).ToArray();
        Assert.Contains(names, name => name.Contains("todo", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(names, name => name.Contains("mode", StringComparison.OrdinalIgnoreCase));
        Assert.All(names, name => Assert.Matches("(?i)todo|mode", name));
    }

    [Fact]
    public async Task CompactionDropsOldDraftsButPreservesTheGoalAndLatestExchangeAsync()
    {
        string draft = string.Concat(Enumerable.Repeat(" draft", 3900));
        var responses = Enumerable.Range(1, 8).Select(index => MODE_CALL
            .Replace("resp_first", $"resp_{index}").Replace("fc_mode", $"fc_{index}")
            .Replace("call_a", $"call_{index}")
            .Replace("\"output\":[", $$$"""
                "output":[{"type":"message","role":"assistant","id":"msg_{{{index}}}","status":"completed",
                "content":[{"type":"output_text","text":"section-{{{index}}}{{{draft}}}","annotations":[]}]},
                """));
        var handler = new ScriptedHandler([.. responses, FINAL_ANSWER]);
        using var http = new HttpClient(handler);
        var planner = CreatePlanner(http, 9);
        await planner.PlanAsync("Design a release", default);
        Assert.Contains("section-1", handler.Requests[1].GetProperty("input").GetRawText());
        var last = handler.Requests[^1].GetProperty("input").GetRawText();
        Assert.DoesNotContain("section-1", last);
        Assert.Contains("section-8", last);
        Assert.Contains("Design a release", last);
    }

    [Fact]
    public void PlannerRefusesResearchOptions()
    {
        Assert.Throws<ArgumentException>(() => Command.Parse(["plan", "goal", "--file", "notes.txt"]));
        Assert.Throws<ArgumentException>(() => Command.Parse(["plan"]));
    }

    [Fact]
    public async Task NamedPlannerResumesLocallyAndOnlyCommitsCompleteAnswersAsync()
    {
        var command = Command.Parse(["plan", "--session", "release", "Design a release"]);
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var settings = Options.Create(new SessionOptions
            {
                SessionName = command.SessionName,
                DirectoryPath = directory.FullName
            });
            using var first = new HttpClient(new ScriptedHandler(MODE_CALL, FINAL_ANSWER));
            await CreatePlanner(first, 3, settings).PlanAsync(command.Question, default);
            var path = Assert.Single(directory.GetFiles("*.json", SearchOption.AllDirectories)).FullName;
            var before = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain("fixture", before);
            Assert.Null(new ConversationStore(settings).Load());
            using var failed = new HttpClient(new ScriptedHandler(MODE_CALL));
            await Assert.ThrowsAsync<TurnLimitExceededException>(() =>
                CreatePlanner(failed, 1, settings).PlanAsync("Fail", default));
            Assert.Equal(before, await File.ReadAllTextAsync(path));
            var handler = new ScriptedHandler(FINAL_ANSWER);
            using var second = new HttpClient(handler);
            await CreatePlanner(second, 2, settings).PlanAsync("Refine", default);
            var request = Assert.Single(handler.Requests);
            Assert.False(request.GetProperty("store").GetBoolean());
            Assert.Contains(command.Question, request.GetProperty("input").GetRawText());
            Assert.Contains("Draft, test, deploy.", request.GetProperty("input").GetRawText());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    private static PlanRunner CreatePlanner(HttpClient http, int maxTurns, IOptions<SessionOptions>? settings = null)
    {
        var options = Options.Create(new OpenAiOptions { ApiKey = "fixture" });
        var trace = Session.CreateTrace(Session.CreateConsole(TextWriter.Null));
        var provider = ResponsesClient.CreateProvider(http, options, trace);
        var services = new ServiceCollection();
        if (settings is not null)
        {
            services.AddSingleton(settings)
                .AddSingleton(options)
                .AddSingleton(provider)
                .AddSingleton<IAgentSessionStore, PlanningSessionStore>();
        }
        using var fixtures = services.BuildServiceProvider();
        var store = settings is null ? null : fixtures.GetRequiredService<IAgentSessionStore>();
        return new PlanRunner(new PlanningChatClient(provider, options),
            Options.Create(new RunOptions { MaxTurns = maxTurns }), store);
    }

    [Fact]
    public async Task StopsAtTheConfiguredPlanningBudgetAsync()
    {
        var handler = new ScriptedHandler(MODE_CALL);
        using var http = new HttpClient(handler);
        var planner = CreatePlanner(http, 1);
        await Assert.ThrowsAsync<TurnLimitExceededException>(() => planner.PlanAsync("Design a release", default));
        Assert.Single(handler.Requests);
    }

    private const string MODE_CALL = """
        {"id":"resp_first","status":"completed","object":"response","model":"gpt-5.4-mini",
         "output":[{"type":"function_call","id":"fc_mode","name":"mode_get","arguments":"{}","call_id":"call_a"}]}
        """;
    private const string FINAL_ANSWER = """
        {"id":"resp_end","status":"completed","object":"response","model":"gpt-5.4-mini",
         "output":[{"type":"message","role":"assistant","id":"msg_a","status":"completed",
         "content":[{"type":"output_text","text":"Draft, test, deploy.","annotations":[]}]}]}
        """;
}
