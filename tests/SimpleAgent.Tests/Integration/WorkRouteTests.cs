using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class WorkRouteTests : IDisposable
{
    [Theory]
    [InlineData("Summarize both", WorkStrategy.Single)]
    [InlineData("Read independently. Quote both. Give a colour or ambiguous if they differ.", WorkStrategy.Single)]
    [InlineData("Quote both records. Give a number or unknown.", WorkStrategy.Single)]
    [InlineData("Quote both records", WorkStrategy.CheckedSequential)]
    [InlineData("Quote both. Read each independently.", WorkStrategy.CheckedParallel)]
    [InlineData("Quote both. Do not read in parallel.", WorkStrategy.CheckedSequential)]
    [InlineData("Quote both. Read in parallel, then read the second.", WorkStrategy.CheckedSequential)]
    [InlineData("Check two independent sources. Cite both.", WorkStrategy.CheckedSequential)]
    [InlineData("Укажи точные строки. Прочитай оба файла независимо.", WorkStrategy.CheckedParallel)]
    [InlineData("Процитируй документы. Не читай параллельно.", WorkStrategy.CheckedSequential)]
    [InlineData("Прочитай независимо, но по очереди. Укажи точные строки.", WorkStrategy.CheckedSequential)]
    public void ChoosesFromTheGoalAndMetadataOnly(string goal, WorkStrategy expected)
    {
        var route = WorkRoute.Choose(goal, Pair(), new WorkOptions(), new RunOptions());
        Assert.Equal(expected, route!.Strategy);
        Assert.DoesNotContain("private", route.Reason);
        Assert.DoesNotContain(goal, route.Reason);
    }

    [Theory]
    [InlineData(7, 4, 2, 2, WorkStrategy.Single)]
    [InlineData(8, 3, 2, 2, WorkStrategy.Single)]
    [InlineData(8, 4, 1, 2, WorkStrategy.CheckedSequential)]
    [InlineData(8, 4, 2, 1, WorkStrategy.Single)]
    [InlineData(8, 4, 2, 2, WorkStrategy.CheckedParallel)]
    public void ChecksCapacityBeforePlanning(int requests, int tools, int width, int turns, WorkStrategy expected)
    {
        var limits = new WorkOptions { MaxRequests = requests, MaxTools = tools, MaxParallelism = width };
        var route = WorkRoute.Choose(GOAL, Pair(), limits, new RunOptions { MaxTurns = turns });
        Assert.Equal(expected, route!.Strategy);
    }

    [Fact]
    public void OnlyOptsInForStandaloneLocalTasks()
    {
        var setup = Pair();
        var run = new RunOptions();
        var limits = new WorkOptions();
        Assert.Null(WorkRoute.Choose(GOAL, setup with { Adaptive = false, Validate = true }, limits, run));
        foreach (var other in new[]
        {
            setup with { Mcp = true }, setup with { Web = true }, setup with { Parallel = true },
            setup with { Validate = true }, setup with { Profile = "notes" }, setup with { Knowledge = ["extra"] },
            setup with { Skill = "skill" }
        })
        {
            Assert.Throws<ArgumentException>(() => WorkRoute.Choose(GOAL, other, limits, run));
        }
        foreach (string[] files in new string[][] { [], ["a.txt"], ["a.txt", "b.zip"], ["a.txt", "b.pdf", "c.txt"] })
        {
            var route = WorkRoute.Choose(GOAL, setup with { Files = files }, limits, run);
            Assert.Equal(WorkStrategy.Single, route!.Strategy);
        }
    }

    [Theory]
    [InlineData("--validate")]
    [InlineData("--parallel")]
    [InlineData("--mcp")]
    [InlineData("--web")]
    [InlineData("--adaptive")]
    public void RejectsConflictingCliFlagsInEitherOrder(string flag)
    {
        Assert.Throws<ArgumentException>(() => Command.Parse(["task", "start", "a", "--adaptive", flag, GOAL]));
        Assert.Throws<ArgumentException>(() => Command.Parse(["task", "start", "a", flag, "--adaptive", GOAL]));
    }

    [Fact]
    public async Task SinglePausesWithoutPlanningAndPreservesJsonAnswersAcrossResumeAsync()
    {
        const string answer = """{"answer":"Literal","questions":["data"],"fulfilled":false,"claims":[]}""";
        var handler = new ScriptedHandler(Complete("direct", Message(answer)));
        using var host = WorkFixture.Create(_directory.FullName, handler);
        await host.StartAsync();
        var command = Command.Parse(["task", "start", "direct", "--adaptive", "--plan-only", "private-goal"]);
        Assert.Equal(WorkState.Paused, await command.Work!.ExecuteAsync(host.Services, default));
        Assert.Empty(handler.Requests);
        var store = host.Services.GetRequiredService<IWorkStore>();
        var paused = store.Get("direct");
        Assert.Equal(WorkStrategy.Single, paused.Route!.Strategy);
        Assert.Single(paused.Steps);
        var result = await host.Services.GetRequiredService<IWorkEngine>().ContinueAsync("direct",
            false, null, default);
        Assert.Equal(WorkState.Completed, result.State);
        Assert.Equal(answer, Assert.Single(result.Results));
        Assert.Equal(paused.Route, store.Get("direct").Route);
        Assert.False(Assert.Single(result.Timeline).Planning);
        Assert.Contains("private-goal", Assert.Single(handler.Requests).ToString());
        string stats = WorkCommand.Statistics(result);
        Assert.DoesNotContain("private-goal", stats);
        Assert.Contains("Single", stats);
        Assert.Contains(paused.Route.Reason, stats);
        await host.StopAsync();
    }

    [Fact]
    public async Task ManualEditAndExplicitReplanReplaceTheDirectStepAsync()
    {
        var handler = new ScriptedHandler(WorkFixture.PLAN);
        using var host = WorkFixture.Create(_directory.FullName, handler);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var setup = new WorkSetup { Adaptive = true, PlanOnly = true };
        await engine.CreateAsync("edited", "Summarize", setup, null, default);
        var edited = host.Services.GetRequiredService<IWorkStore>().Edit("edited", ["Review", "Answer"]);
        Assert.Null(edited.Route);
        await engine.CreateAsync("replace", "Summarize", setup, null, default);
        var revised = await engine.ReplanAsync("replace", null, default);
        Assert.Null(revised.Route);
        Assert.Equal(WorkState.Paused, revised.State);
        Assert.True(Assert.Single(revised.Timeline).Planning);
        await host.StopAsync();
    }

    private static WorkSetup Pair() => new() { Files = ["private.PDF", "private.xlsx"], Adaptive = true };

    public void Dispose() => _directory.Delete(true);

    private const string GOAL = "Read each independently. Give exact rows.";
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
}
