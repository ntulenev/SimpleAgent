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
public sealed class PilotRegressionTestsRepairs : PilotTestBase
{
    [Theory]
    [InlineData("beacon", "no", "parallel")]
    [InlineData("freight", "yes", "sequential")]
    [InlineData("relay", "Ravi", "parallel")]
    [InlineData("canal", "Cedar", "sequential")]
    public async Task RepairsIncorrectDecisionsUsingExistingObservationsAsync(string id, string wrong, string mode)
    {
        var sample = AutonomousPilot.ReleaseSuite.Cases.Single(row => row.Id == id);
        var paths = sample.WriteFiles(_directory.FullName);
        var reads = await ReleaseReadsAsync(paths);
        int reports = 0;
        var handler = new ScriptedHandler
        {
            Respond = request =>
            {
                if (request.TryGetProperty("previous_response_id", out var previous))
                {
                    bool west = previous.GetString() == sample.WestName;
                    string valid = west ? sample.WestLine : sample.EastLine;
                    string other = (id, west) switch
                    {
                        ("relay", true) => "A2 | relay | expired | Ravi",
                        ("relay", false) => "R3 | reserve | confirmed | Ravi",
                        ("canal", true) => "L4 | lock | active | Cedar",
                        ("canal", false) => "B11 | evening | confirmed | Cedar",
                        _ => valid
                    };
                    string[] facts = valid == other ? [valid] : [other, valid];
                    string observation = request.GetProperty("input")[0].GetProperty("output").GetString()!;
                    Assert.All(facts, fact => Assert.Contains(fact, observation));
                    return Complete("rows", Message(JsonSerializer.Serialize(new { facts })));
                }
                if (request.TryGetProperty("stream", out var stream) && stream.GetBoolean())
                {
                    if (BoundFile(request) is { } file)
                    {
                        return Complete(file, reads[file]);
                    }
                    bool repair = reports++ > 0;
                    int ordinal = repair && id is "relay" or "canal" ? 2 : 1;
                    return Complete("report", Message(JsonSerializer.Serialize(new
                    {
                        decision = "Result: " + (repair ? sample.Expected : wrong),
                        support = new[] { $"F1.{ordinal}", $"F2.{ordinal}" },
                        fulfilled = true
                    })));
                }
                return Reply(sample, mode, request, facts: true);
            }
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = mode == "parallel" };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, "Review the evidence. " + sample.Goal, setup, null, default);
        Assert.True(job.State == WorkState.Completed, job.Error);
        Assert.Equal(1, job.Repairs);
        Assert.Equal(2, job.Tools);
        Assert.Equal(7, job.Requests);
        Assert.True(sample.Correct(job.Results[^1]));
        Assert.True(sample.Located(job.Results[^1], null, job));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("gate", false)]
    [InlineData("tuning", true)]
    [InlineData("paint", true)]
    [InlineData("shuttle", false)]
    public async Task VerifiesRequestedUncertaintyAgainstActualRowsAsync(string id, bool parallel)
    {
        var sample = AutonomousPilot.ReleaseSuite.Cases.Single(row => row.Id == id);
        var paths = sample.WriteFiles(_directory.FullName);
        var reads = await ReleaseReadsAsync(paths);
        string mode = parallel ? "parallel" : "sequential";
        int reports = 0;
        var handler = new ScriptedHandler
        {
            Respond = request =>
            {
                if (!request.TryGetProperty("stream", out var stream) || !stream.GetBoolean())
                {
                    return Reply(sample, mode, request, facts: true, plannedOperation: id == "paint" ? "add" : null);
                }
                if (request.TryGetProperty("previous_response_id", out _))
                {
                    return Reply(sample, mode, request, facts: true);
                }
                if (BoundFile(request) is { } file)
                {
                    return Complete(file, reads[file]);
                }
                if (id == "shuttle" && reports++ == 0)
                {
                    return Reply(sample with { Expected = "no" }, mode, request, facts: true);
                }
                if (sample.Expected != "ambiguous")
                {
                    return Reply(sample, mode, request, facts: true);
                }
                string answer = $"Result: ambiguous\n{sample.WestLine}\n{sample.EastLine}";
                return Complete("conflict", Message(JsonSerializer.Serialize(new
                {
                    answer,
                    fulfilled = true,
                    claims = new[]
                    {
                        new { claim = sample.WestLine, quote = sample.WestLine, source = "S1.1" },
                        new { claim = sample.EastLine, quote = sample.EastLine, source = "S2.1" }
                    },
                    conflicts = new[] { "The two rules specify different values." },
                    assumptions = Array.Empty<string>(),
                    questions = Array.Empty<string>()
                })));
            }
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = parallel };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, "Review the evidence. " + sample.Goal, setup, null, default);
        Assert.True(job.State == WorkState.Completed, job.Error);
        Assert.Equal(0, job.Replans);
        Assert.Equal(id == "shuttle" ? 1 : 0, job.Repairs);
        Assert.Equal(2, job.Tools);
        Assert.Equal(3, job.Results.Length);
        Assert.True(sample.Correct(job.Results[^1]));
        Assert.True(sample.Located(job.Results[^1], null, job));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("harvest", true, true, "O2 | pears B | packed | 72", "pears A")]
    [InlineData("returns", false, false, "C3 | keyboard | confirmed | 14", "monitor")]
    [InlineData("spools", true, false, "S7 | copper | compact | 20", "standard")]
    [InlineData("trays", false, true, "K4 | red | boxed | 198", "loose")]
    [InlineData("returns", true, false, "C3 | keyboard | confirmed | 14", "monitor", true)]
    [InlineData("spools", false, false, "S7 | copper | compact | 20", "standard", true)]
    public async Task BindsTheOnlyMatchingOperandAsync(string id, bool parallel, bool west, string wrong, string filter,
        bool omitted = false)
    {
        var sample = AutonomousPilot.ReleaseSuite.Cases.Single(row => row.Id == id);
        var paths = sample.WriteFiles(_directory.FullName);
        var reads = await ReleaseReadsAsync(paths);
        string target = west ? sample.WestName : sample.EastName;
        string other = west ? sample.EastName : sample.WestName;
        int attempts = 0;
        var handler = new ScriptedHandler
        {
            Respond = request =>
            {
                if (!request.TryGetProperty("stream", out var stream) || !stream.GetBoolean())
                {
                    string instruction = id == "returns" ? "Read monitors" : "Read";
                    List<object> steps =
                    [
                        new { kind = "read", file = sample.WestName, instruction, parallel = false },
                        new { kind = "read", file = sample.EastName, instruction, parallel },
                        new { kind = "calculate", operation = sample.Operation.ToString()!.ToLowerInvariant(),
                            left = "F1.1", right = "F2.1" }
                    ];
                    if (sample.FinalOperation is not null)
                    {
                        steps.Add(new { kind = "calculate", operation = "divide", left = "F3.1", right = "F2.1" });
                    }
                    steps.Add(new { kind = "answer", instruction = "Report" });
                    var plan = JsonNode.Parse(WorkFixture.PLAN)!;
                    plan["output"]![0]!["content"]![0]!["text"] = JsonSerializer.Serialize(new { steps });
                    return plan.ToJsonString();
                }
                if (request.TryGetProperty("previous_response_id", out var previous))
                {
                    string name = previous.GetString()!;
                    string correct = name == sample.WestName ? sample.WestLine : sample.EastLine;
                    string[] facts = name == target
                        && attempts++ == 0 ? omitted ? [wrong] : [wrong, correct] : [correct];
                    string observation = request.GetProperty("input")[0].GetProperty("output").GetString()!;
                    Assert.All(facts, fact => Assert.Contains(fact, observation));
                    return Complete("rows", Message(JsonSerializer.Serialize(new { facts })));
                }
                if (BoundFile(request) is { } file)
                {
                    if (file == target && attempts > 0)
                    {
                        string input = request.GetProperty("input").ToString();
                        Assert.Contains(west ? "F1.1" : "F2.1", input);
                        Assert.Contains(filter, input);
                        Assert.DoesNotContain(other, input);
                    }
                    return Complete(file, reads[file]);
                }
                string result = sample.FinalOperation is null ? "{F3.1}" : "{F4.1}";
                string template = "Result: " + result + "\n{F1.1}\n{F2.1}";
                return Complete("report", Message(JsonSerializer.Serialize(new { template, fulfilled = true })));
            }
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = parallel };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, sample.Goal, setup, null, default);
        Assert.True(job.State == WorkState.Completed, job.Error);
        job = host.Services.GetRequiredService<IWorkStore>().Get(sample.Id);
        Assert.Equal(0, job.Repairs);
        Assert.True(job.Evidence[^1].RenderedLocally);
        Assert.Equal(5, job.Requests);
        Assert.Equal(1, attempts);
        var expected = SimpleAgent.Models.Tasks.FactId.Create(west ? 1 : 2, omitted ? 1 : 2);
        Assert.Equal(omitted, job.Evidence[west ? 0 : 1].RecoveredRows);
        Assert.Equal(expected, job.Evidence[west ? 0 : 1].Operand?.Reference);
        var executed = job.Evidence[2].ExecutedFormula!;
        Assert.Equal(expected, west ? executed.Left : executed.Right);
        var planned = WorkFormula.Parse(job, job.Steps, 2)!;
        Assert.Equal(planned, planned.Bind(job with { FixedOperands = true }));
        Assert.Equal(executed, planned.Bind(job));
        Assert.Equal(2, job.Timeline.Count(request => !request.Planning && request.Step == (west ? 2 : 1)));
        Assert.Empty(job.Buffered);
        Assert.True(sample.Correct(job.Results[^1]));
        Assert.True(sample.Located(job.Results[^1], null, job));
        Assert.True(sample.CalculatorVerified(null, job));
        await host.StopAsync();
    }
}
