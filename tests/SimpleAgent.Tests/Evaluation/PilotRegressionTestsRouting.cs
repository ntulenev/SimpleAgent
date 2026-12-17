using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;
using PilotCase = AutonomousPilot.Case;

namespace SimpleAgent.Tests;

[Trait("Category", "Evaluation")]
public sealed class PilotRegressionTestsRouting : PilotTestBase
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RoutedSinglePublishesVerifiableSourcesAndChargesEveryTurnAsync(bool duplicate)
    {
        var sample = AutonomousPilot.QualificationSuite.Cases.Single(row => row.Id == "patron");
        var paths = sample.WriteFiles(_directory.FullName);
        var pdf = await AgentHost.LoadAttachmentAsync(paths[0], default);
        var report = JsonSerializer.Serialize(new
        {
            result = duplicate ? $"Result: {sample.Expected}\n{sample.WestLine}\n{sample.EastLine}" : sample.Expected,
            first = sample.WestLine,
            second = sample.EastLine
        });
        var handler = new ScriptedHandler(
            Complete("primary", Read("page", sample.WestName, "file1", pdf.Pdf!.CurrentSignedPage!.Value),
                Call("select", "select_attachment", """{"number":2}""")),
            Complete("second", Read("right", sample.EastName, "file2")),
            Complete("report", Message(report)));
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var job = await engine.CreateAsync(sample.Id, sample.Goal,
            new WorkSetup { Files = paths, Adaptive = true }, null, default);
        Assert.Equal(WorkState.Completed, job.State);
        Assert.Equal(WorkStrategy.Single, job.Route!.Strategy);
        Assert.Null(job.Route.FallbackFrom);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(handler.Requests.Count, job.Requests);
        Assert.False(job.MissingUsage);
        Assert.True(sample.Correct(job.Results[^1]));
        Assert.True(sample.Located(job.Results[^1], null, job));
        await host.StopAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResumesTheAdaptiveCheckedStrategyWithoutAnExtraDecisionCallAsync(bool parallel)
    {
        var sample = PilotCase.Mixed.Single(row => row.Id == "refund");
        var paths = sample.WriteFiles(_directory.FullName);
        var goal = parallel ? sample.Goal : sample.Goal.Replace("read each independently", "read sequentially");
        var handler = new ScriptedHandler
        {
            Respond = request => Reply(sample, parallel ? "parallel" : "sequential", request, facts: true)
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var plan = await engine.CreateAsync(sample.Id, goal,
            new WorkSetup { Files = paths, Adaptive = true, PlanOnly = true }, null, default);
        Assert.Equal(WorkState.Paused, plan.State);
        Assert.True(plan.Validate);
        Assert.Equal(parallel, plan.Parallel);
        Assert.Equal(parallel ? WorkStrategy.CheckedParallel : WorkStrategy.CheckedSequential, plan.Route!.Strategy);
        Assert.Single(handler.Requests);
        var result = await engine.ContinueAsync(sample.Id, false, null, default);
        Assert.Equal(WorkState.Completed, result.State);
        Assert.Equal(plan.Route, result.Route);
        Assert.Equal(5, handler.Requests.Count);
        Assert.True(result.Evidence[^1].RenderedLocally);
        Assert.True(sample.Correct(result.Results[^1]));
        Assert.True(sample.CalculatorVerified(null, result));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("gallery", true)]
    [InlineData("ferry", false)]
    [InlineData("parcel", true)]
    [InlineData("kiln", false)]
    [InlineData("curtain", false)]
    [InlineData("roast", true)]
    [InlineData("exams", false)]
    [InlineData("bottles", true)]
    public async Task RendersFromSavedFactsWithoutTheLastModelRequestAsync(string id, bool parallel)
    {
        var sample = AutonomousPilot.AdaptiveSuite.Cases.Single(row => row.Id == id);
        var paths = sample.WriteFiles(_directory.FullName);
        var reads = await ReleaseReadsAsync(paths);
        string mode = parallel ? "parallel" : "sequential";
        var handler = new ScriptedHandler
        {
            Respond = request =>
            {
                if (!request.TryGetProperty("stream", out var stream) || !stream.GetBoolean())
                {
                    return Reply(sample, mode, request, facts: true,
                        plannedOperation: sample.Operation?.ToString().ToLowerInvariant());
                }
                if (request.TryGetProperty("previous_response_id", out _))
                {
                    return Reply(sample, mode, request, facts: true);
                }
                string file = BoundFile(request) ?? throw new InvalidOperationException("Unexpected synthesis call.");
                return Complete(file, reads[file]);
            }
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: id == "curtain" ? 5 : 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = parallel };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, sample.Goal, setup, null, default);
        Assert.Equal(WorkState.Completed, job.State);
        Assert.Equal(5, job.Requests);
        Assert.True(job.Evidence[^1].RenderedLocally);
        Assert.True(sample.Correct(job.Results[^1]));
        Assert.True(sample.Located(job.Results[^1], null, job));
        Assert.True(sample.CalculatorVerified(null, job) is not false);
        var pending = job with { Evidence = job.Evidence[..^1], Results = job.Results[..^1] };
        Assert.Null(WorkFinalizer.Render(pending with { Web = true }));
        Assert.Null(WorkFinalizer.Render(pending with { Goal = "Review carefully. " + job.Goal }));
        Assert.Null(WorkFinalizer.Render(pending with { Notes = ["Check exceptions"] }));
        var missing = pending.Evidence[0] with { Facts = [] };
        Assert.Null(WorkFinalizer.Render(pending with { Evidence = pending.Evidence.SetItem(0, missing) }));
        await host.StopAsync();
    }
}
