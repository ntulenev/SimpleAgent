using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Turns;
using SimpleAgent.Models.Tasks;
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
using SimpleAgent.OpenAI;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class WorkTestsEvidence : WorkTestBase
{
    [Theory]
    [InlineData("{\"answer\":\"ok\",\"fulfilled\":false,")]
    [InlineData("{\"template\":\"result\",\"fulfilled\":false}")]
    [InlineData("```json\n{\"questions\":[\"Confirm?\"]}")]
    public async Task BrokenControlResponsesRequireReviewAsync(string payload)
    {
        using var host = Build(new ScriptedHandler(PLAN, Complete("ask", Message(payload))));
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var item = await engine.StartAsync("broken", "Compute", [], false, false, null, default);
        Assert.Equal(WorkState.NeedsReview, item.State);
        Assert.Empty(item.Results);
        await host.StopAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AmbiguousStepFieldsNeverOverrideUserQuestions(bool validate)
    {
        const string input = """
            {"answer":"draft","claims":[{"claim":"draft","source":"read_file","quote":"draft"}],
            "questions":["Confirm?"],"conflicts":[],"assumptions":[],"fulfilled":false}
            """;
        var item = new WorkItem
        {
            Name = "input",
            Goal = "Read",
            Model = "m",
            Provider = "local",
            Steps = ["Read"],
            Validate = validate,
            Limits = new()
        };
        WorkEvidence Read(string json) => WorkEvidence.Collect(item,
            new RunResult(new ModelTurn(new ResponseId("r"), [], json, [], 3), [])).Evidence;
        Assert.Equal("Confirm?", Assert.Single(Read(input).Questions));
        foreach (var extra in new[] { "\"questions\":[]", "\"Questions\":[]", "\"fulfilled\":true" })
        {
            Assert.False(Read(input[..^1] + "," + extra + "}").Structured);
        }
        Assert.False(Read(input.Replace("\"quote\":", "\"quote\":\"other\",\"quote\":")).Structured);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidQuestionsCannotCompleteAStepAsync(bool validate)
    {
        var question = Complete("ask", Message("""
            {"answer":"ok","questions":["Confirm?"],"claims":[],"assumptions":[],"conflicts":[],
            "fulfilled":false,"Questions":[]}
            """));
        using var host = Build(new ScriptedHandler(PLAN, question));
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var item = validate
            ? await engine.StartValidatedAsync("ask", "Compute", [], false, false, null, default)
            : await engine.StartAsync("ask", "Compute", [], false, false, null, default);
        Assert.Equal(WorkState.NeedsReview, item.State);
        Assert.Empty(item.Results);
        await host.StopAsync();
    }

    [Fact]
    public async Task ComputesSavedFactsWithoutAModelRequestAsync()
    {
        var path = Path.Combine(_root.FullName, "input.txt");
        await File.WriteAllTextAsync(path, "West | 47\nEast | 68");
        var handler = new ScriptedHandler(PLAN, Complete("read", Call("a", "read_file", "{}")),
            Complete("facts", Message("""{"facts":["West | 47","East | 68"]}""")),
            Complete("end", Message("""
                {"answer":"115\nWest | 47\nEast | 68","fulfilled":true,"claims":[
                {"claim":"115","quote":"115","source":"S2.1"},
                {"claim":"West | 47","quote":"West | 47","source":"S1.1"},
                {"claim":"East | 68","quote":"East | 68","source":"S1.1"}],
                "conflicts":[],"questions":[],"assumptions":[]}
                """)));
        using var host = Build(handler, 4);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        await engine.StartValidatedAsync("sum", "Add", [path], false, true, null, default);
        var store = host.Services.GetRequiredService<IWorkStore>();
        store.Edit("sum", ["[file:input.txt] Read", "[calc:add F1.1 F1.2]", "Report"]);
        var job = await engine.ContinueAsync("sum", false, null, default);
        Assert.Equal(WorkState.Completed, job.State);
        Assert.Equal("115", job.Results[1]);
        Assert.Equal("47 + 68 = 115", Assert.Single(job.Evidence[1].Sources).Detail);
        Assert.Equal(4, job.Requests);
        Assert.Equal(2, job.Tools);
        Assert.DoesNotContain(job.Timeline, row => row.Step == 2 && !row.Planning);
        await host.StopAsync();
    }

    [Theory]
    [InlineData("Result: yes", "F2.1", true)]
    [InlineData("Result: yes", "F1.1", false)]
    [InlineData("Result: yes", "F3.1", false)]
    [InlineData("Result: 100", "F2.1", false)]
    [InlineData("Result: yes\nExtra", "F2.1", false)]
    public void RequiresSeparateObservationsForOneDecision(string decision, string east, bool valid)
    {
        const string inspection = "Orchid | inspection | pass";
        const string customs = "Copper | customs | clear";
        var item = new WorkItem
        {
            Name = "release",
            Goal = "Use west.txt and east.txt",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Files = [new("west.txt", "w"), new("east.txt", "e")],
            Validate = true,
            Steps = ["Read west", "Read east", "Decide"],
            Results = [inspection, customs],
            Evidence =
            [
                new WorkEvidence
                {
                    Step = 1, Sources = [new("S1.1", "read_file", "west.txt", inspection, "", true)],
                    Facts = [new("F1.1", "S1.1", inspection)]
                },
                new WorkEvidence
                {
                    Step = 2, Sources = [new("S2.1", "read_file", "east.txt", customs, "", true)],
                    Facts = [new("F2.1", "S2.1", customs)]
                }
            ]
        };
        var json = JsonSerializer.Serialize(new { decision, support = new[] { "F1.1", east }, fulfilled = true });
        var draft = WorkTemplate.Render(item, json, new WorkEvidence { Step = 3 });
        Assert.Equal(valid, draft is not null);
        if (draft is not null)
        {
            Assert.Equal("accept", WorkValidation.Check(item, draft));
            Assert.Equal(["S1.1", "S2.1"],
                draft.Evidence.Claims.Where(c => c.Claim == decision).Select(c => c.SourceId));
            Assert.Equal($"Result: yes\n{inspection}\n{customs}", draft.Answer.ReplaceLineEndings("\n"));
        }
    }

    [Theory]
    [InlineData("Site\tName\tTier", "\tJune\t", "June", true)]
    [InlineData("Name\tTier", "\tJune\tA", "June", false)]
    [InlineData("Name | City", "June | Pine", "June", true)]
    [InlineData("City | Supplier name", "Cedar | June", "June", true)]
    [InlineData("City\tName\tTier", "Cedar\tJUNE\tA", "June", true)]
    [InlineData("Имя участника | Город", "June | Pine", "June", true)]
    [InlineData("City | Name", "Pine | June", "Pine", false)]
    [InlineData("Name | City", "Junebug | Pine", "June", false)]
    [InlineData("Name | City", "June | Pine | Extra", "June", false)]
    [InlineData("Name | Manager name", "June | June", "June", false)]
    [InlineData("Code | City", "June | Pine", "June", false)]
    public void FollowsNamedColumnsAcrossLayouts(string header, string east, string name, bool valid)
    {
        const string west = "Pine | June | ready | Blue";
        var sources = new Dictionary<SourceId, WorkSource>
        {
            [SourceId.Create(1, 1)] = new("S1.1", "read_file", "a.txt",
                "City | Name | State | Zone\n" + west, "", true),
            [SourceId.Create(2, 1)] = new("S2.1", "read_file", "b.txt", header + "\r\n" + east, "", true)
        };
        var evidence = new WorkEvidence { Claims = [new(west, west, "S1.1"), new(east, east, "S2.1")] };
        var draft = new WorkDraft($"Result: {name}\n{west}\n{east}", evidence, "");
        const string goal = "Which supplier is eligible? Give the name.";
        string[] required = ["a.txt", "b.txt"];
        Assert.Equal(valid, WorkEntities.Supported(goal, draft, required, sources));
        Assert.False(WorkEntities.Supported(goal, draft with { Answer = draft.Answer + "\nJune | extra" },
            required, sources));
        var partial = evidence with { Claims = [new(west, "Pine | June", "S1.1"), new(east, east, "S2.1")] };
        Assert.False(WorkEntities.Supported(goal, draft with { Evidence = partial }, required, sources));
    }

    [Theory]
    [InlineData("Heath", "Bud | booth | Heath", true)]
    [InlineData("heath", "Bud | booth | Heath", true)]
    [InlineData("Heath", "Bud | booth | Heathland", false)]
    [InlineData("Heath", "Heath | booth | Lake", false)]
    [InlineData("Palm", "Palm | booth | Lake", true)]
    [InlineData("Palm", "Bud | booth | Heath", false)]
    public void ChecksNamesInTheSameColumnAcrossCitedRecords(string name, string east, bool valid)
    {
        const string west = "Palm | available | Heath";
        const string goal = "Какой зал подходит? Укажи название.";
        var sources = new Dictionary<SourceId, WorkSource>
        {
            [SourceId.Create(1, 1)] = new("S1.1", "read_file", "a.txt", west, "", true),
            [SourceId.Create(2, 1)] = new("S2.1", "read_file", "b.txt", east, "", true)
        };
        var evidence = new WorkEvidence { Claims = [new(west, west, "S1.1"), new(east, east, "S2.1")] };
        var draft = new WorkDraft($"Ответ: {name}\n{west}\n{east}", evidence, "");
        string[] files = ["a.txt", "b.txt"];
        Assert.Equal(valid, WorkEntities.Supported(goal, draft, files, sources));
        Assert.True(WorkEntities.Supported("Compare the records", draft, files, sources));
        Assert.False(WorkEntities.Supported(goal, draft with { Answer = draft.Answer + "\nX | Y | Z" },
            files, sources));
        var partial = evidence with { Claims = [new(west, "Heath", "S1.1"), new(east, east, "S2.1")] };
        Assert.False(WorkEntities.Supported(goal, draft with { Evidence = partial }, files, sources));
    }

    [Theory]
    [InlineData("Result: yes\r\nWest\r\nEast", "East", true)]
    [InlineData("Result: yes\nWest\nEast", "West", false)]
    [InlineData("Result: yes\nWest\nWest", "West", false)]
    [InlineData("Result: yes\nWest\nWest", "East", false)]
    [InlineData("Result: yes\nWest\nEast!", "East", false)]
    [InlineData("Result: yes\nWest", "East", false)]
    [InlineData("Result: 35\nWest\nEast", "East", false)]
    [InlineData("Result: yes\nWest\nEast\nExtra", "East", false)]
    public void RecoversOnlyUniqueExactRowsFromSeparateObservations(string template, string east, bool valid)
    {
        var item = new WorkItem
        {
            Name = "verify",
            Goal = "Use west.txt and east.txt",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Files = [new("west.txt", "w"), new("east.txt", "e")],
            Validate = true,
            Steps = ["Read west", "Read east", "Decide"],
            Results = ["West", east],
            Evidence =
            [
                new WorkEvidence
                {
                    Step = 1, Sources = [new("S1.1", "read_file", "west.txt", "West", "", true)],
                    Facts = [new("F1.1", "S1.1", "West")]
                },
                new WorkEvidence
                {
                    Step = 2, Sources = [new("S2.1", "read_file", "east.txt", east, "", true)],
                    Facts = [new("F2.1", "S2.1", east)]
                }
            ]
        };
        var evidence = new WorkEvidence { Step = 3 };
        string response = JsonSerializer.Serialize(new { template, fulfilled = true });
        var draft = WorkTemplate.Render(item, response, evidence);
        Assert.Equal(valid, draft is not null);
        if (draft is not null)
        {
            Assert.True(draft.Evidence.RecoveredRows);
            Assert.Equal("accept", WorkValidation.Check(item, draft));
            Assert.Equal("Missing evidence from extra.txt", WorkValidation.Check(item with
            {
                Files = [.. item.Files, new("extra.txt", "x")],
                Goal = item.Goal + " and extra.txt"
            }, draft));
        }
    }

    [Theory]
    [InlineData("Remaining: {F2.1} from {F1.1}", "accept")]
    [InlineData("From {F1.1} we have {F2.1} remaining.", "accept")]
    [InlineData("Remaining: {F2.1}", "Missing evidence from west.txt")]
    [InlineData("Just {F1.1}", "Missing calculated result")]
    [InlineData("Remaining: 76 from {F1.1}", null)]
    [InlineData("Remaining: {F3.1} from {F1.1}", null)]
    [InlineData("Remaining: {F2.1} from {bad}", null)]
    public void RendersOnlyCommittedFactsAndRequiresTheCalculationAndInput(string template, string? expected)
    {
        const string row = "Lime | approved capacity | 203";
        var item = new WorkItem
        {
            Name = "verify",
            Goal = "Use west.txt",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Files = [new("west.txt", "w")],
            Validate = true,
            Steps = ["Read", "Compute", "Report"],
            Results = [row, "76"],
            Evidence =
            [
                new WorkEvidence
                {
                    Step = 1, Sources = [new("S1.1", "read_file", "west.txt", row, "", true)],
                    Facts = [new("F1.1", "S1.1", row)]
                },
                new WorkEvidence
                {
                    Step = 2, Sources = [new("S2.1", "calculator", "formula", "76", "203 - 127 = 76")],
                    Facts = [new("F2.1", "S2.1", "76")]
                }
            ]
        };
        var evidence = new WorkEvidence { Step = 3 };
        var draft = WorkTemplate.Render(item, JsonSerializer.Serialize(new { template, fulfilled = true }), evidence);
        Assert.Equal(expected, draft is null ? null : WorkValidation.Check(item, draft));
        Assert.Null(WorkTemplate.Render(item, JsonSerializer.Serialize(new { template, fulfilled = false }), evidence));
        if (expected == "accept")
        {
            Assert.Contains(row, draft!.Answer);
            Assert.Contains("76", draft.Answer);
            Assert.DoesNotContain("{F", draft.Answer);
        }
    }

    [Fact]
    public async Task RecordsTheSelectedFileForEachReadAsync()
    {
        string[] files = ["a.txt", "b.txt"];
        files = files.Select(name => Path.Combine(_root.FullName, name)).ToArray();
        foreach (var file in files)
        {
            await File.WriteAllTextAsync(file, Path.GetFileName(file));
        }
        var handler = new ScriptedHandler(PLAN, Complete("one", Call("a", "read_file", "{}"),
            Call("switch", "select_attachment", """{"number":2}""")),
            Complete("two", Call("b", "read_file", "{}")), Complete("done", Message("Read")),
            Complete("report", Message("Summary")));
        using var host = Build(handler);
        await host.StartAsync();
        var result = await host.Services.GetRequiredService<IWorkEngine>()
            .StartAsync("multi", "read both", files, false, false, null, default);
        Assert.Equal(["a.txt", "b.txt"], result.Evidence[0].Sources.Select(s => s.Origin).ToArray());
        await host.StopAsync();
    }

    [Fact]
    public async Task AppliesApprovedKnowledgeSkillAndNotesAcrossThePlanAsync()
    {
        var skill = _root.CreateSubdirectory("review-metrics");
        string path = Path.Combine(_root.FullName, "library.txt");
        await File.WriteAllTextAsync(path, "Dispatch registry supply code BlueHarbor");
        await File.WriteAllTextAsync(Path.Combine(skill.FullName, "SKILL.md"), """
            ---
            name: review-metrics
            description: Analyze dispatches.
            ---
            Check the denominator twice.
            """);
        var handler = new ScriptedHandler(PLAN, Complete("one", Message("First")), Complete("two", Message("Final")));
        using var host = Build(handler);
        await host.StartAsync();
        var memory = host.Services.GetRequiredService<IMemoryWorkspace>();
        memory.SelectProfile("dispatch");
        memory.Add("fact", "Dispatch registry requires SteelSummary");
        memory.SelectProfile(null);
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var item = await engine.CreateAsync("research", "Dispatch registry supply", new WorkSetup
        {
            Knowledge = [path],
            Skill = skill.FullName,
            Profile = "dispatch"
        }, null, default);
        Assert.Equal(WorkState.Completed, item.State);
        Assert.Null(memory.ActiveProfile);
        Assert.All(handler.Requests, request =>
        {
            Assert.Contains("SteelSummary", request.ToString());
            Assert.Contains("denominator", request.ToString());
            Assert.Contains("BlueHarbor", request.ToString());
        });
        Assert.DoesNotContain("SteelSummary", WorkCommand.Statistics(item));
        await host.StopAsync();
    }
}
