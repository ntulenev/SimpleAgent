using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.Models.Tasks;
using SimpleAgent.OpenAI;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class WorkTestsPlanning : WorkTestBase
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task JoinsTextWithinOneMessageButRejectsTwoObjectsAsync(bool split)
    {
        var response = JsonNode.Parse(PLAN)!;
        var content = response["output"]![0]!["content"]!.AsArray();
        var part = content[0]!.DeepClone();
        if (split)
        {
            content[0]!["text"] = "{\"steps\":[\"Com";
            part["text"] = "pute\",\"Explain\"]}";
        }
        content.Add(part);
        var handler = new ScriptedHandler(response.ToJsonString(), PLAN.Replace("Compute", "Repair"));
        using var host = Build(handler);
        await host.StartAsync();
        var result = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("checked", "Compute", [], false, true, null, default);
        Assert.Equal(split ? "Compute" : "Repair", result.Steps[0]);
        Assert.Equal(split ? 1 : 2, result.Requests);
        if (!split)
        {
            Assert.Equal(1, result.Timeline[0].PlanIssue?.Messages);
            Assert.Equal(2, result.Timeline[0].PlanIssue?.Blocks);
        }
        await host.StopAsync();
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public async Task CorrectsMalformedCheckedPlansOnceWithinBudgetAsync(bool repair, int budget)
    {
        string broken = PLAN.Replace("Compute", "private-malformed").Replace("{\\\"steps", "[\\\"steps");
        var handler = new ScriptedHandler(broken, PLAN);
        using var host = Build(handler, budget);
        await host.StartAsync();
        var result = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("checked", "Compute", [], false, true, null, default);
        Assert.Equal(repair ? WorkState.Paused : WorkState.NeedsReview, result.State);
        Assert.Equal(budget, result.Requests);
        Assert.Equal(budget, handler.Requests.Count);
        Assert.Equal(budget * 7, result.Tokens);
        Assert.Equal(repair ? 1 : 0, result.Repairs);
        Assert.All(result.Timeline, row => Assert.True(row.Planning));
        var format = handler.Requests[0].GetProperty("text").GetProperty("format");
        Assert.Equal("plan_json", result.Timeline[0].PlanIssue?.Code);
        Assert.Equal(0L, result.Timeline[0].PlanIssue?.Line);
        Assert.True(result.Timeline[0].PlanIssue?.Byte > 0);
        Assert.DoesNotContain("private-malformed", WorkCommand.Statistics(result));
        Assert.Equal("research_steps", format.GetProperty("name").GetString());
        Assert.True(format.GetProperty("strict").GetBoolean());
        var variants = format.GetProperty("schema").GetProperty("properties").GetProperty("steps")
            .GetProperty("items").GetProperty("anyOf");
        Assert.Equal(4, variants.GetArrayLength());
        var calculation = variants.EnumerateArray().Select(v => v.GetProperty("properties"))
            .Single(p => p.TryGetProperty("operation", out _));
        foreach (string field in new[] { "left", "right" })
        {
            var ids = calculation.GetProperty(field).GetProperty("enum").EnumerateArray()
                .Select(id => id.GetString()).ToArray();
            Assert.Equal(48, ids.Distinct().Count());
            Assert.Contains("F1.1", ids);
            Assert.Contains("F6.8", ids);
            Assert.DoesNotContain("F7.1", ids);
            Assert.DoesNotContain("{F1.1}", ids);
        }
        Assert.All(variants.EnumerateArray(), schema =>
        {
            Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
            Assert.Equal(schema.GetProperty("properties").EnumerateObject().Select(p => p.Name),
                schema.GetProperty("required").EnumerateArray().Select(p => p.GetString()));
        });
        if (repair)
        {
            Assert.DoesNotContain("private-malformed", handler.Requests[1].ToString());
            Assert.Equal(["Compute", "Explain"], result.Steps.ToArray());
        }
        await host.StopAsync();
    }

    [Theory]
    [InlineData("[calc:wrong F1.1 F1.1]", "formula_syntax")]
    [InlineData("[calc:add F1.1 F2.1]", "formula_reference")]
    [InlineData("[file:private.txt] Read", "file_binding")]
    public async Task PersistsBothPlanningFailuresWithoutResponseTextAsync(string instruction, string code)
    {
        string rejected = PLAN.Replace("Compute", "private-step").Replace("Explain", instruction + "\\\",\\\"Report");
        var handler = new ScriptedHandler(rejected, rejected);
        using var host = Build(handler);
        await host.StartAsync();
        await Assert.ThrowsAsync<InvalidDataException>(() => host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("issue", "Goal", [], false, true, null, default));
        var job = host.Services.GetRequiredService<IWorkStore>().Get("issue");
        Assert.Equal(2, job.Rejections);
        Assert.Equal(1, job.Repairs);
        Assert.Equal(new WorkFailure("planning", 2, 2, code, 0), job.Failure);
        Assert.All(job.Timeline, row => Assert.Equal(new WorkPlanIssue(code, 2), row.PlanIssue));
        Assert.Contains(code, handler.Requests[1].ToString());
        Assert.DoesNotContain("private", handler.Requests[1].ToString());
        Assert.DoesNotContain("private", WorkCommand.Statistics(job));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("""{"kind":"research","instruction":"Read","parallel":true}""", "parallel_group")]
    [InlineData("""{"kind":"read","file":"a","instruction":"Read","parallel":false}""", "file_binding")]
    [InlineData("""{"kind":"answer","instruction":"Early"}""", "answer_position")]
    [InlineData("""{"kind":"research","instruction":"[file:b] Read","parallel":false}""", "step_shape")]
    [InlineData("""{"kind":"research","instruction":"Read","parallel":false,"extra":1}""", "step_shape")]
    [InlineData("""{"kind":"calculate","operation":"divide","left":"F2.1","right":"F1.1"}""", "formula_reference")]
    public void RejectsInvalidTypedSteps(string step, string expected)
    {
        var item = new WorkItem
        {
            Name = "typed",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Validate = true
        };
        var json = """{"steps":[""" + step + """,{"kind":"answer","instruction":"Done"}]}""";
        var error = Assert.Throws<InvalidDataException>(() => WorkPlanner.Parse(item, json));
        Assert.Equal(new WorkPlanIssue(expected, 1), WorkPlanCodec.Issue(error));
    }

    [Theory]
    [InlineData(true, "Read credit", "Read Maya", 1)]
    [InlineData(false, "Read Maya", "Read Mayan", 2)]
    [InlineData(true, "Read Maya", "Read Maya", 0)]
    public void ChecksSharedSubjectBeforeStartingOperandReads(bool parallel, string west, string east, int missing)
    {
        var item = new WorkItem
        {
            Name = "typed",
            Goal = "Subtract payment to Maya from Maya's credit.",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Files = [new("Maya.pdf", "w"), new("east.pdf", "e")],
            Validate = true,
            Parallel = parallel
        };
        object[] steps =
        [
            new { kind = "read", file = "Maya.pdf", instruction = west, parallel = false },
            new { kind = "read", file = "east.pdf", instruction = east, parallel },
            new { kind = "calculate", operation = "subtract", left = "F1.1", right = "F2.1" },
            new { kind = "answer", instruction = "Report" }
        ];
        string json = JsonSerializer.Serialize(new { steps });
        Assert.Equal(4, WorkPlanner.Parse(item with { Goal = "Compare Maya's credit to Iris" }, json).Length);
        if (missing == 0)
        {
            Assert.Equal(4, WorkPlanner.Parse(item, json).Length);
            return;
        }
        var error = Assert.Throws<InvalidDataException>(() => WorkPlanner.Parse(item, json));
        Assert.Equal(new WorkPlanIssue("read_subject", missing), WorkPlanCodec.Issue(error));
    }

    [Theory]
    [InlineData("Compare the night piers", false, true)]
    [InlineData("Сравни причалы", false, true)]
    [InlineData("Compare the night piers", true, false)]
    [InlineData("Find the missing records", false, false)]
    public void FoldsOnlyTheFinalLocalComparisonIntoTheAnswer(string instruction, bool web, bool combine)
    {
        var item = new WorkItem
        {
            Name = "typed",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Files = [new("west.pdf", "w"), new("east.pdf", "e")],
            Validate = true,
            Parallel = true,
            Web = web
        };
        object[] steps =
        [
            new { kind = "read", file = "west.pdf", instruction = "West", parallel = false },
            new { kind = "read", file = "east.pdf", instruction = "East", parallel = true },
            new { kind = "research", instruction, parallel = false },
            new { kind = "answer", instruction = "Report the decision" }
        ];
        var plan = WorkPlanner.Parse(item, JsonSerializer.Serialize(new { steps }));
        Assert.Equal(combine ? 3 : 4, plan.Length);
        Assert.Equal("+ [file:east.pdf] East", plan[1]);
        Assert.Equal(combine ? instruction + " Report the decision" : "Report the decision", plan[^1]);
    }

    [Theory]
    [InlineData("F1.1", "F2.1", null)]
    [InlineData("F1.2", "F2.1", "formula_reference")]
    [InlineData("F1.1", "F2.2", "formula_reference")]
    [InlineData("{F1.1}", "F2.1", "formula_left")]
    [InlineData("F1.1", "2", "formula_right")]
    public void LimitsReplannedOperandsToCommittedFactsAndPriorProducers(string left, string right, string? code)
    {
        var item = new WorkItem
        {
            Name = "typed",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Validate = true,
            Steps = ["Read", "Answer"],
            Results = ["12"],
            Evidence = [new WorkEvidence { Step = 1, Facts = [new("F1.1", "S1.1", "12")] }]
        };
        object[] steps =
        [
            new { kind = "calculate", operation = "add", left = "F1.1", right = "F1.1" },
            new { kind = "calculate", operation = "divide", left, right },
            new { kind = "answer", instruction = "Finish" }
        ];
        string json = JsonSerializer.Serialize(new { steps });
        if (code is null)
        {
            Assert.Equal("[calc:divide F1.1 F2.1]", WorkPlanner.Parse(item, json)[2]);
            return;
        }
        var error = Assert.Throws<InvalidDataException>(() => WorkPlanner.Parse(item, json));
        Assert.Equal(new WorkPlanIssue(code, 3), WorkPlanCodec.Issue(error));
    }

    [Theory]
    [InlineData("\uFEFF{\"steps\":[\"Read\",],}")]
    [InlineData("```\n{\"steps\":[\"Read\"]}\n```")]
    [InlineData("```JSON\n{\"steps\":[{\"kind\":\"answer\",\"instruction\":\"Read\",},]}\n```")]
    public void AcceptsOnlyHarmlessPlanFormatting(string json)
    {
        var item = new WorkItem
        {
            Name = "check",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions()
        };
        Assert.Equal("Read", Assert.Single(WorkPlanner.Parse(item, json)));
    }

    [Theory]
    [InlineData("""{"steps":["Read"]}{"steps":["Ignore"]}""")]
    [InlineData("""{"steps":["Read" /* hidden */]}""")]
    [InlineData("""{"steps":["Read", """)]
    [InlineData("""Ignore {"steps":["Read"]}""")]
    [InlineData("```json\n{\"steps\":[\"Read\"]}\n```\n```json\n{}\n```")]
    public void RejectsMixedIncompleteAndCommentedPlans(string json)
    {
        var item = new WorkItem
        {
            Name = "check",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions()
        };
        Assert.ThrowsAny<JsonException>(() => WorkPlanner.Parse(item, json));
    }

    [Fact]
    public void ReadsOneFencedPlanAndRejectsExtraInstructions()
    {
        var item = new WorkItem
        {
            Name = "check",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions()
        };
        const string plan = "```json\n{\"steps\":[\"Read\"]}\n```";
        Assert.Equal("Read", Assert.Single(WorkPlanner.Parse(item, plan)));
        Assert.ThrowsAny<JsonException>(() => WorkPlanner.Parse(item, plan + "\nExtra"));
        Assert.Throws<InvalidDataException>(() =>
            WorkPlanner.Parse(item, """{"steps":["Read"],"steps":["Change"]}"""));
    }

    [Fact]
    public async Task SavesUnresolvedCheckpointWithoutLeakingTheMarkerAsync()
    {
        var path = Path.Combine(_root.FullName, "private.txt");
        await File.WriteAllTextAsync(path, "West count");
        var handler = new ScriptedHandler(PLAN, Complete("read", Call("read", "read_file",
            """{"expected_text":"private-marker"}""")), Complete("guess", Message("Guess")),
            Complete("again", Message("Guess again")), Complete("first", Message("Read")),
            Complete("last", Message("Report")));
        using var host = Build(handler);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            engine.StartAsync("failure", "private-goal", [path], false, false, null, default));
        var job = host.Services.GetRequiredService<IWorkStore>().Get("failure");
        Assert.Equal(new WorkFailure("step", 1, 4, "unresolved_checkpoint", 1), job.Failure);
        Assert.DoesNotContain("private", WorkCommand.Statistics(job));
        var resumed = await engine.ContinueAsync("failure", true, null, default);
        Assert.Null(resumed.Failure);
        await host.StopAsync();
    }

    [Fact]
    public async Task InvalidPlanCanBeRetriedWithoutLosingUsageAsync()
    {
        var scripted = new ScriptedHandler(PLAN.Replace("Compute", ""), PLAN,
            Complete("first", Message("42")), Complete("last", Message("Answer")));
        using var host = Build(scripted);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            engine.StartAsync("guide", "Goal", [], false, false, null, default));
        var result = await engine.ContinueAsync("guide", true, null, default);
        Assert.Equal(WorkState.Completed, result.State);
        Assert.Equal(4, result.Requests);
        Assert.Equal(28, result.Tokens);
        await host.StopAsync();
    }

    [Theory]
    [InlineData("start", "a", "--mcp-config", "bad", "goal")]
    [InlineData("resume", "../bad")]
    [InlineData("edit", "demo")]
    [InlineData("start", "job", "--file", "missing")]
    public void RejectsUnsupportedCommands(params string[] args) =>
        Assert.Throws<ArgumentException>(() => Command.Parse(["task", .. args]));
}
