using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Hosting;
using Xunit;
using Xunit.Abstractions;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class AgentTeamEvaluationTests : WorkTestBase
{
    public AgentTeamEvaluationTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Theory]
    [InlineData(true, true, 6)]
    [InlineData(false, true, 4)]
    [InlineData(true, false, 6)]
    public async Task CompareResearchModesAsync(bool supported, bool approved, int requests)
    {
        var baseline = await MeasureAsync(false, supported, approved);
        var team = await MeasureAsync(true, supported, approved);
        Assert.Equal(supported && approved, team.Published);
        Assert.Equal(baseline.Published, team.Published);
        Assert.Equal(baseline.Supported, team.Supported);
        Assert.Equal(1, team.Questions);
        Assert.Equal(requests, team.Requests);
        Assert.Equal(1, team.Tools);
        Assert.Equal(requests * 7, team.Tokens);
        Assert.Equal(requests * 0.000009m, team.EstimatedUsd);
        Assert.Equal(baseline with { Elapsed = team.Elapsed }, team);
        Assert.True(baseline.Elapsed > TimeSpan.Zero);
        Assert.True(team.Elapsed > TimeSpan.Zero);
        _output.WriteLine($"Standard elapsed {baseline.Elapsed.TotalMilliseconds:F1} ms");
        _output.WriteLine($"Team elapsed {team.Elapsed.TotalMilliseconds:F1} ms");
        _output.WriteLine($"Published {team.Published}, calls {team.Requests}, tokens {team.Tokens}");
    }

    [Fact]
    public async Task ResumedTeamPublishesBufferedSiblingWithoutRepeatingItsModelCallsAsync()
    {
        int calls = 0;
        var handler = new ScriptedHandler
        {
            Respond = payload => Interlocked.Increment(ref calls) == 1 ? PLAN
                : payload.GetRawText().Contains("function_call_output", StringComparison.Ordinal)
                    ? Finding("found", "calculator", "6") : Calculate()
        };
        using var host = Build(handler);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var store = host.Services.GetRequiredService<IWorkStore>();
        var setup = new WorkSetup
        {
            Research = new ResearchBrief("Local sources", "Verify totals", "Summary") { Team = true },
            Parallel = true
        };
        var task = await engine.CreateAsync("restart", "Check totals", setup, null, default);
        var plan = store.Edit(task, ["[data] Compute", "+ Verify independently", "Report"]);
        var stopped = await engine.ResumeReviewedAsync(plan, false, item =>
        {
            if (item.Buffered.Length == 1 && item.State == WorkState.Running)
            {
                store.Pause(item.Name);
            }
        }, default);
        Assert.Equal(WorkState.Paused, stopped.State);
        Assert.Single(stopped.AgentResults);
        Assert.Single(stopped.Buffered);
        Assert.Equal(5, stopped.Requests);
        await host.StopAsync();

        var remaining = new ScriptedHandler(DeepResearchTests.ReviewResponse(true, requirements: 4, claims: 2),
            Finding("report", "S1.1", "6"), DeepResearchTests.ReviewResponse(true, requirements: 4));
        using var next = Build(remaining);
        await next.StartAsync();
        var finished = await next.Services.GetRequiredService<IWorkEngine>()
            .ResumeReviewedAsync(stopped, false, null, default);
        Assert.Equal(WorkState.Completed, finished.State);
        Assert.Equal(3, remaining.Requests.Count);
        Assert.Equal(8, finished.Requests);
        Assert.Equal(56, finished.Tokens);
        Assert.Equal(3, finished.AgentResults.Length);
        Assert.Empty(finished.Buffered);
        await next.StopAsync();
    }

    private async Task<ResearchMetrics> MeasureAsync(bool team, bool supported, bool approved)
    {
        using var host = Build(new ScriptedHandler(PLAN, Priced(Calculate()),
            Priced(Finding("found", "calculator", "6")), DeepResearchTests.ReviewResponse(true, supported),
            Priced(Finding("report", "S1.1", "6")),
            DeepResearchTests.ReviewResponse(approved)), priced: true);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var setup = new WorkSetup
        {
            Research = new ResearchBrief("Local sources", "Verify totals", "Summary") { Team = team }
        };
        var task = await engine.CreateAsync(team ? "specialists" : "ordinary", "Compare totals", setup, null, default);
        var result = await engine.ResumeReviewedAsync(task, false, null, default);
        Assert.Equal(supported && approved ? WorkState.Completed : WorkState.NeedsReview, result.State);
        if (!supported || !approved)
        {
            Assert.Throws<InvalidOperationException>(() => result.FinalResult);
        }
        Assert.Null((result with { MissingUsage = true }).Metrics!.Tokens);
        await host.StopAsync();
        return Assert.IsType<ResearchMetrics>(result.Metrics);
    }

    private static string Priced(string response) =>
        response.Replace("\"total_tokens\":7", "\"input_tokens\":5,\"output_tokens\":2,\"total_tokens\":7",
            StringComparison.Ordinal);

    private readonly ITestOutputHelper _output;
}
