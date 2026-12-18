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
public sealed class WorkTestsDocuments : WorkTestBase
{
    [Theory]
    [InlineData("both", "[file:east.txt] Read", "Missing evidence from east.txt")]
    [InlineData("Compare west.txt and east.txt", "Read", "Missing evidence from east.txt")]
    [InlineData("Compare west.txt and northeast.txt", "Read", "accept")]
    public void RequiresDistinctCitedInputsEvenWhenBothWereRead(string goal, string lookup, string expected)
    {
        var item = new WorkItem
        {
            Name = "verify",
            Goal = goal,
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Files = [new("west.txt", "w"), new("east.txt", "e")],
            Steps = [lookup, "Compare"],
            Results = ["Lookup"],
            Evidence = [new WorkEvidence
            {
                Step = 1, Sources = [new("S1.1", "read_file", "west.txt", "West", "", true),
                    new("S1.2", "read_file", "east.txt", "East", "", true)]
            }]
        };
        var first = new WorkClaim("West", "West", "S1.1");
        var second = new WorkClaim("East", "East", "S1.2");
        var draft = new WorkDraft("West West", new WorkEvidence
        {
            Step = 2,
            Structured = true,
            Fulfilled = true,
            Claims = [first, first]
        }, "");
        Assert.Equal(expected, WorkValidation.Check(item, draft));
        var fixedDraft = draft with
        {
            Answer = "West East",
            Evidence = draft.Evidence with { Claims = [first, second] }
        };
        Assert.Equal("accept", WorkValidation.Check(item, fixedDraft));
    }

    [Theory]
    [InlineData(true, false, WorkState.Completed, 5)]
    [InlineData(true, true, WorkState.WaitingForInput, 3)]
    [InlineData(false, false, WorkState.WaitingForInput, 2)]
    public async Task RecoversOneBoundLookupWithoutAnsweringUserDecisionsAsync(bool lookup, bool repeat,
        WorkState expected, int calls)
    {
        string path = Path.Combine(_root.FullName, "east.txt");
        await File.WriteAllTextAsync(path, "Lilac");
        string question = Complete("ask", Message(JsonSerializer.Serialize(new
        {
            answer = "Lookup pending",
            claims = Array.Empty<string>(),
            needsLookup = lookup,
            questions = new[] { lookup ? "Where is the file?" : "Which period?" },
            assumptions = Array.Empty<string>(),
            conflicts = Array.Empty<string>()
        })));
        string step = Complete("record", Message("""
            {"answer":"Lilac","stepComplete":true,"fulfilled":false,
             "claims":[{"claim":"Lilac","source":"read_file","quote":"Lilac"}],
             "conflicts":[],"questions":[],"assumptions":[]}
            """));
        var handler = new ScriptedHandler(PLAN.Replace("Compute", "[file:east.txt] Read"), question,
            repeat ? question : Complete("lookup", Call("read", "read_file", "{}")),
            step, Finding("final", "S1.1", "Lilac", "Lilac"));
        using var host = Build(handler);
        await host.StartAsync();
        var result = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("decision", "Summarize", [path], false, false, null, default);
        Assert.Equal(expected, result.State);
        Assert.Equal(calls, result.Requests);
        Assert.Equal(lookup ? 1 : 0, result.Repairs);
        Assert.Empty(result.Replies);
        if (expected == WorkState.Completed)
        {
            Assert.True(result.Evidence[0].Fulfilled);
            Assert.Equal("Lilac", result.Results[^1]);
        }
        else
        {
            Assert.NotNull(result.Question);
            Assert.Empty(result.Results);
        }
        await host.StopAsync();
    }

    [Theory]
    [InlineData("Result: 646\nSky | billable cartons | 38\nCove | current fee per carton | 17")]
    [InlineData("Result: Raven\nmain | Raven | cleared\nmain | Raven | cleared")]
    public async Task RepairsEarlySynthesisWithAnIsolatedFactRequestAsync(string early)
    {
        const string row = "Cove | current fee per carton | 17";
        string path = Path.Combine(_root.FullName, "east.txt");
        await File.WriteAllTextAsync(path, row);
        var handler = new ScriptedHandler(PLAN.Replace("Compute", "[file:east.txt] Extract current fee"),
            Complete("read", Call("a", "read_file", "{}")), Complete("early", Message(early)),
            Complete("again", Call("b", "read_file", "{}")),
            Complete("facts", Message(JsonSerializer.Serialize(new
            {
                facts = new[] { row },
                question = "",
                conflict = "",
                needsLookup = false
            }))), Finding("last", "S1.1", row, row));
        using var host = Build(handler);
        await host.StartAsync();
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("isolated", "private-goal", [path], false, false, null, default);
        Assert.Equal(WorkState.Completed, job.State);
        Assert.Equal(1, job.Repairs);
        Assert.Equal(row, job.Results[0]);
        Assert.Equal(6, handler.Requests.Count);
        foreach (var request in handler.Requests.Skip(1).Take(4))
        {
            var format = request.GetProperty("text").GetProperty("format");
            Assert.True(format.GetProperty("strict").GetBoolean());
            Assert.Equal("document_facts", format.GetProperty("name").GetString());
            Assert.DoesNotContain("private-goal", request.ToString());
            Assert.DoesNotContain("Result:", request.ToString());
            Assert.DoesNotContain(request.GetProperty("tools").EnumerateArray(),
                tool => tool.GetProperty("name").GetString() is "calculator" or "web_search");
        }
        Assert.Contains("private-goal", handler.Requests[^1].ToString());
        Assert.False(handler.Requests[^1].TryGetProperty("text", out _));
        await host.StopAsync();
    }

    [Fact]
    public void SeparatesQuestionsFromCommittedDocumentFacts()
    {
        const string question = """{"facts":[],"question":"Which month?","conflict":"","needsLookup":false}""";
        var evidence = new WorkEvidence { Step = 1, Sources = [new("S1.1", "read_file", "a", "row", "", true)] };
        Assert.Empty(WorkFactCodec.Extract(question, evidence, "a", out var blocked));
        Assert.Equal("Which month?", Assert.Single(blocked!.Questions));
        Assert.Empty(WorkFactCodec.Extract(question.Replace("[]", "[\"row\"]"), evidence, "a", out blocked));
        Assert.Null(blocked);
    }

    [Theory]
    [InlineData("Beech | confirmed | Quarry", true)]
    [InlineData("Beech | proposed | Quarry", false)]
    public async Task BuildsIntermediateResultsFromExactBoundPassagesAsync(string quote, bool exact)
    {
        string path = Path.Combine(_root.FullName, "west.txt");
        const string row = "Beech | confirmed | Quarry";
        await File.WriteAllTextAsync(path, row);
        var handler = new ScriptedHandler(PLAN.Replace("Compute", "[file:west.txt] Read"),
            Complete("read", Call("read", "read_file", "{}")),
            Complete("extract", Message(JsonSerializer.Serialize(new { facts = new[] { quote } }))),
            Finding("last", "S1.1", row, "Quarry"));
        using var host = Build(handler, 4);
        await host.StartAsync();
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("extract", "Quote west.txt", [path], false, false, null, default);
        if (exact)
        {
            Assert.Equal(WorkState.Completed, job.State);
            Assert.Equal(row, job.Results[0]);
            Assert.Equal(new WorkFact("F1.1", "S1.1", row), Assert.Single(job.Evidence[0].Facts));
            Assert.Contains("F1.1", handler.Requests[^1].ToString());
        }
        else
        {
            Assert.Equal(WorkState.NeedsReview, job.State);
            Assert.Empty(job.Results);
        }
        await host.StopAsync();
    }

    [Theory]
    [InlineData("add", "47", "68", "115")]
    [InlineData("subtract", "203", "127", "76")]
    [InlineData("multiply", "-2", "2.5", "-5.0")]
    [InlineData("divide", "3", "2", "1.5")]
    [InlineData("divide", "3", "0", null)]
    [InlineData("add", "3 kg", "1", null)]
    [InlineData("subtract", "x", "1", null)]
    [InlineData("add", "2 and 3", "1", null)]
    public void ComputesOnlyExplicitDecimalFacts(string operation, string left, string right, string? expected)
    {
        var item = new WorkItem
        {
            Name = "calc",
            Model = "m",
            Provider = "local",
            Goal = "Run",
            Limits = new WorkOptions(),
            Validate = true,
            Steps = ["Read", "Read", $"[calc:{operation} F1.1 F2.1]", "Report"],
            Results = [left, right],
            Evidence = [new WorkEvidence { Facts = [new("F1.1", "S1.1", "left | " + left)] },
                new WorkEvidence { Facts = [new("F2.1", "S2.1", right)] }]
        };
        var formula = WorkFormula.Parse(item, item.Steps, 2)!;
        var draft = formula.Evaluate(item);
        Assert.Equal(expected, draft?.Answer);
        if (draft is not null)
        {
            Assert.Equal("accept", WorkValidation.Check(item, draft));
            Assert.Equal("F3.1", Assert.Single(draft.Evidence.Facts).Id);
        }
        Assert.Throws<InvalidDataException>(() => WorkFormula.Parse(item, ["[calc:add F1.1 F2.1]", "End"], 0));
        Assert.Throws<InvalidDataException>(() => WorkFormula.Parse(item, ["Read", "[calc:add F1.1 F1.1]"], 1));
    }

    [Theory]
    [InlineData("Count ACTIVE teams", "Blue | active teams | 9", true)]
    [InlineData("Count active teams", "Red | inactive teams | 5", false)]
    [InlineData("Count inactive teams", "Red | inactive teams | 5", true)]
    [InlineData("Count active teams", "9", false)]
    [InlineData("Compare totals", "Red | inactive teams | 5", true)]
    [InlineData("Use price (EUR)", "Other | price (USD) | 3", false)]
    public void MatchesCompleteLabelsAndVerbatimRowsBeforeArithmetic(string goal, string quote, bool expected)
    {
        const string data = "Red | inactive teams | 5\nBlue | active teams | 9\nPrice | price (EUR) | 4\n"
            + "Other | price (USD) | 3";
        var item = new WorkItem
        {
            Name = "verify",
            Goal = goal,
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Validate = true,
            Steps = ["Read", "[calc:add F1.1 F1.1]", "Report"],
            Results = [quote],
            Evidence = [new WorkEvidence
            {
                Step = 1, Sources = [new("S1.1", "read_file", "data.txt", data, "", true)],
                Facts = [new("F1.1", "S1.1", quote)]
            }]
        };
        Assert.Equal(expected, WorkFormula.Parse(item, item.Steps, 1)!.MatchesMeasures(item));
    }

    [Fact]
    public void FollowsChainedCalculationsToTheOriginalCitedRows()
    {
        const string units = "Delivered | 27";
        const string price = "Price | 14";
        const string other = "Returned | 4";
        var item = new WorkItem
        {
            Name = "chain",
            Goal = "Run",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Validate = true,
            Steps = ["Read", "[calc:multiply F1.1 F1.2]", "[calc:add F2.1 F1.2]", "Answer"],
            Results = ["Rows"],
            Evidence =
            [
                new WorkEvidence
                {
                    Step = 1, Sources = [new("S1.1", "read_file", "data.txt", $"{units}\n{price}\n{other}", "", true)],
                    Facts = [new("F1.1", "S1.1", units), new("F1.2", "S1.1", price), new("F1.3", "S1.1", other)]
                }
            ]
        };
        foreach (int index in new[] { 1, 2 })
        {
            var step = WorkFormula.Parse(item, item.Steps, index)!.Evaluate(item)!;
            item = item with { Results = item.Results.Add(step.Answer), Evidence = item.Evidence.Add(step.Evidence) };
        }
        var result = new WorkClaim("392", "392", "S3.1");
        var unitPrice = new WorkClaim(price, price, "S1.1");
        Assert.True(WorkFormula.InputsCited(item, [result, unitPrice, new(units, units, "S1.1")]));
        Assert.False(WorkFormula.InputsCited(item, [result, unitPrice, new(other, other, "S1.1")]));
        Assert.False(WorkFormula.InputsCited(item, [result, unitPrice, new(other, units, "S1.1")]));
    }
}
