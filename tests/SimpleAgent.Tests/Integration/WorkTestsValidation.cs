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
public sealed class WorkTestsValidation : WorkTestBase
{
    [Fact]
    public void MissingLeaseNameFailsBeforeCreatingTheStorageDirectory()
    {
        string root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        using var services = Storage(root);
        var lease = services.GetRequiredService<IWorkLease>();
        Assert.Throws<ArgumentNullException>("name", () => lease.Acquire(null!));
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public async Task ValidatedTaskRepairsOnceAndUsesPreviousEvidenceAsync()
    {
        var scripted = new ScriptedHandler(PLAN, Complete("bad", Message("unsupported")), Calculate(),
            Finding("fixed", "calculator", "6"), Finding("final", "S1.1", "6"));
        using var host = Build(scripted);
        await host.StartAsync();
        var result = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("checked", "Compute", [], false, false, null, default);
        Assert.Equal(WorkState.Completed, result.State);
        Assert.Equal(1, result.Rejections);
        Assert.Equal(1, result.Repairs);
        Assert.Equal(5, result.Requests);
        Assert.Equal(2, result.Results.Length);
        Assert.Null(result.PendingDraft);
        await host.StopAsync();
    }

    [Theory]
    [InlineData(3, 0)]
    [InlineData(4, 1)]
    public async Task BlocksWrongCalculationAndStopsWithinBudgetAsync(int requests, int repairs)
    {
        var scripted = new ScriptedHandler(PLAN, Calculate(), Finding("wrong", "calculator", "6", "Total 16"),
            Complete("again", Message("No sources")));
        using var host = Build(scripted, requests);
        await host.StartAsync();
        var item = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("checked", "Compute", [], false, false, null, default);
        Assert.Equal(WorkState.NeedsReview, item.State);
        Assert.Equal(requests, item.Requests);
        Assert.Equal(repairs, item.Repairs);
        Assert.Empty(item.Results);
        Assert.NotNull(item.PendingDraft);
        Assert.Throws<InvalidOperationException>(() => item.Export(Path.Combine(_root.FullName, "draft.md")));
        await host.StopAsync();
    }

    [Fact]
    public async Task ConflictReplansPendingStepsAndStopsForReviewAsync()
    {
        var conflict = Complete("conflict", Message("""
            {"answer":"Two totals","claims":[],"questions":[],"conflicts":["A vs B"],"assumptions":[]}
            """));
        var scripted = new ScriptedHandler(PLAN, conflict, PLAN.Replace("Compute", "Compare"));
        using var host = Build(scripted);
        await host.StartAsync();
        var item = await host.Services.GetRequiredService<IWorkEngine>()
            .StartValidatedAsync("checked", "Compute", [], false, false, null, default);
        Assert.Equal(WorkState.NeedsReview, item.State);
        Assert.Equal("Compare", item.Steps[0]);
        Assert.Contains("A vs B", scripted.Requests[^1].ToString());
        Assert.Equal(1, item.Replans);
        Assert.Empty(item.Results);
        await host.StopAsync();
    }

    [Fact]
    public async Task PersistsClarificationAndResumesOnlyAfterExplicitAnswerAsync()
    {
        var question = Complete("ask", Message("""
            {"answer":"Clarify","claims":[],"questions":["Which period?"],"assumptions":[],"conflicts":[]}
            """));
        var scripted = new ScriptedHandler(PLAN, question);
        using var host = Build(scripted);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var waiting = await engine.StartAsync("guide", "Compute", [], false, false, null, default);
        Assert.Equal(WorkState.WaitingForInput, waiting.State);
        Assert.Empty(waiting.Results);
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ContinueAsync("guide", false, null, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ReplanAsync("guide", null, default));
        await host.StopAsync();
        var next = new ScriptedHandler(Complete("a", Message("42")), Complete("b", Message("Done")));
        using var other = Build(next);
        await other.StartAsync();
        var store = other.Services.GetRequiredService<IWorkStore>();
        Assert.Equal("Which period?", store.Get("guide").Question);
        Assert.Throws<ArgumentException>(() => store.Answer(waiting, " "));
        Assert.Throws<InvalidOperationException>(() => store.Answer(waiting with { Requests = 0 }, "stale"));
        var stale = waiting with { Revision = waiting.Revision - 1 };
        Assert.Throws<InvalidOperationException>(() => store.Answer(stale, "stale"));
        Assert.Empty(store.Get("guide").Replies);
        var saved = store.Answer(waiting, "December");
        Assert.Equal(WorkState.Paused, saved.State);
        Assert.Empty(next.Requests);
        Assert.Throws<InvalidOperationException>(() => store.Answer(waiting, "later"));
        var result = await other.Services.GetRequiredService<IWorkEngine>()
            .ContinueAsync("guide", false, null, default);
        Assert.Equal(WorkState.Completed, result.State);
        Assert.Equal(4, result.Requests);
        Assert.Contains("December", next.Requests[0].ToString());
        Assert.DoesNotContain("December", WorkCommand.Statistics(result));
        await other.StopAsync();
    }

    [Theory]
    [InlineData("Sent 71 crates", "Crates = 17", false)]
    [InlineData("Sent 17 crates", "Crates = 17", true)]
    [InlineData("Mass 17 kg", "Mass 17 mg", false)]
    [InlineData("Rate 10%", "Rate 10", false)]
    [InlineData("Mass 1,5 kg", "Mass 1.5 kg", true)]
    [InlineData("Mass 1 kg", "Mass 11 kg", false)]
    public void ChecksNumbersAndUnitsInsideClaims(string text, string quote, bool valid)
    {
        var source = new WorkSource("S1.1", "read_file", "a.txt", quote, "");
        Assert.Equal(valid, WorkQuantities.Supported(new WorkClaim(text, quote, source.Id), source));
    }

    [Theory]
    [InlineData("170", false)]
    [InlineData("1717", false)]
    [InlineData("17 and 0", true)]
    [InlineData("17 and 17", true)]
    [InlineData("-17", false)]
    [InlineData("17 kg", false)]
    public void RequiresOneClaimToCoverEachWholeQuantity(string answer, bool valid)
    {
        const string quote = "A 17 B 0";
        var item = new WorkItem
        {
            Name = "verify",
            Goal = "Report the quoted price",
            Model = "m",
            Provider = "local",
            Limits = new(),
            Validate = true,
            Steps = ["Report"]
        };
        var evidence = new WorkEvidence
        {
            Step = 1,
            Structured = true,
            Fulfilled = true,
            Sources = [new("S1.1", "read_file", "total.txt", quote, "", true)],
            Claims = [new WorkClaim("17", quote, "S1.1")]
        };
        if (answer.Contains('0'))
        {
            evidence = evidence with { Claims = evidence.Claims.Add(new WorkClaim("0", quote, "S1.1")) };
        }
        var draft = new WorkDraft(answer, evidence, string.Empty);
        Assert.Equal(valid, WorkValidation.Check(item, draft) == "accept");
    }

    [Theory]
    [InlineData("Mass 175 kg; row 17", "Mass 17", false)]
    [InlineData("Mass 175 kg; row 17", "Mass 175 kg", true)]
    [InlineData("Mass 175 kg; Mass 17", "Mass 17", true)]
    [InlineData("Price 7 million; page 7", "Price 7", false)]
    [InlineData("Price 7 million; page 7", "Price 7 million", true)]
    [InlineData("17 kg; 1 kg; 17", "17 kg; 1 kg; 1", false)]
    public void ChecksNumbersWithinOneOccurrence(string source, string quote, bool valid)
    {
        var item = new WorkItem
        {
            Name = "verify",
            Goal = "Report",
            Model = "m",
            Provider = "local",
            Limits = new(),
            Validate = true,
            Steps = ["Report"]
        };
        var evidence = new WorkEvidence
        {
            Step = 1,
            Structured = true,
            Fulfilled = true,
            Sources = [new("S1.1", "read_file", "total.txt", source, "", true)],
            Claims = [new WorkClaim(quote, quote, "S1.1")]
        };
        Assert.Equal(valid, WorkValidation.Check(item, new WorkDraft(quote, evidence, "")) == "accept");
    }

    [Theory]
    [InlineData("1", "3", "1e3", false)]
    [InlineData("1", "3", "1E+3", false)]
    [InlineData("1", "250", "1\u202f250", false)]
    [InlineData("1", "250", "1 250", false)]
    [InlineData("1", "250", "1\u00a0250", false)]
    [InlineData("1", "250", "1 and 250", true)]
    [InlineData("1", "250", "1\t250", true)]
    [InlineData("1", "250", "1\n250", true)]
    public void SeparatesIndependentNumbersFromCompoundValues(string first, string second, string answer, bool valid)
    {
        Assert.Equal(valid, WorkQuantities.Covered(answer,
            [new WorkClaim(first, first, "S1.1"), new WorkClaim(second, second, "S1.2")]));
    }

    [Theory]
    [InlineData("Cost 7", "Cost 7\u202fmillion", false)]
    [InlineData("Cost 7 USD", "Cost 7 USD million", false)]
    [InlineData("Cost 7 USD million", "Cost 7 million USD", true)]
    [InlineData("Mass 1\u202f250 kg", "Mass 1\u202f250 kg", true)]
    [InlineData("Rate 1e-3", "Rate 1E-3", true)]
    [InlineData("Rate 1e-3", "Rate 1E-2", false)]
    [InlineData("Price 17 GBP", "Price 17 CHF", false)]
    [InlineData("Price GBP 17", "Price 17 GBP", true)]
    [InlineData("Price 7", "Price 7 million", false)]
    [InlineData("Price 7 million GBP", "Price GBP 7 million", true)]
    [InlineData("Price 7 million GBP", "Price 7 billion GBP", false)]
    [InlineData("Price 7 million GBP", "Price 7 million CHF", false)]
    [InlineData("Price 7 million", "Price 7", false)]
    [InlineData("7 млн руб", "7 млрд руб", false)]
    [InlineData("try 7", "Price 7", true)]
    [InlineData("7 for the year", "Price 7", true)]
    [InlineData("Rate 5‰", "Rate 5%", false)]
    [InlineData("Price $17", "Price €17", false)]
    [InlineData("Price $17", "Price $17", true)]
    [InlineData("Price $17", "Price 17", false)]
    [InlineData("Price 17 USD", "Price EUR 17", false)]
    [InlineData("Price 17 USD", "Price USD 17", true)]
    [InlineData("Price -£17", "Price £17", false)]
    [InlineData("Price −€17", "Price €-17", true)]
    public void ChecksCurrencyInTheCompleteDraft(string quote, string answer, bool valid)
    {
        var item = new WorkItem
        {
            Name = "verify",
            Goal = "Report the quoted price",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Validate = true,
            Steps = ["Report"]
        };
        var evidence = new WorkEvidence
        {
            Step = 1,
            Structured = true,
            Fulfilled = true,
            Sources = [new("S1.1", "read_file", "total.txt", quote, "", true)],
            Claims = [new WorkClaim(answer, quote, "S1.1")]
        };
        var draft = new WorkDraft(answer, evidence, string.Empty);
        Assert.Equal(valid, WorkValidation.Check(item, draft) == "accept");
        Assert.False(WorkQuantities.Covered("Price €17", [new WorkClaim("17", "17", "S1.1")]));
    }

    [Fact]
    public void RejectsACopiedAmountWhenTheGoalRequiresCalculation()
    {
        var item = new WorkItem
        {
            Name = "verify",
            Goal = "Use the calculator",
            Model = "m",
            Provider = "local",
            Limits = new WorkOptions(),
            Validate = true,
            Steps = ["Report"]
        };
        var evidence = new WorkEvidence
        {
            Step = 1,
            Structured = true,
            Fulfilled = true,
            Sources = [new("S1.1", "read_file", "total.txt", "137", "", true)],
            Claims = [new WorkClaim("137", "137", "S1.1")]
        };
        var draft = new WorkDraft("Result: 137", evidence, string.Empty);
        Assert.Contains("calculator", WorkValidation.Check(item, draft));
    }

    [Fact]
    public void ChecksInteriorQuantitiesOnFlattenedPdfPages()
    {
        const string page = "Page 2/2 · offset=0 · end of page\nHarbour access - night crew Current - signed " +
            "W2 | day | authorized | Pier 8 W3 | night | authorized | Pier 6 W4 | night | suspended | Pier 8";
        const string row = "W3 | night | authorized | Pier 6";
        var source = new WorkSource("S1.1", "pdf_read_page", "west.pdf", page, "");
        Assert.True(WorkQuantities.Supported(new WorkClaim(row, row, source.Id), source));
        Assert.False(WorkQuantities.Supported(new WorkClaim("Pier 8", row, source.Id), source));
        Assert.False(WorkQuantities.Covered(page, [new WorkClaim("2", "2", source.Id),
            new WorkClaim("0", "0", source.Id), new WorkClaim("8", "8", source.Id)]));
    }

    [Fact]
    public void ChecksUnreportedNumbersAndPartialMatches()
    {
        var claim = new WorkClaim("17", "17", "S1.1");
        Assert.False(WorkQuantities.Covered("117", [claim]));
        Assert.False(WorkQuantities.Covered("17 kg", [claim]));
        Assert.False(WorkQuantities.Covered("17 crates and 9 boxes", [claim]));
        Assert.True(WorkQuantities.Covered("17 crates", [claim]));
    }

    [Theory]
    [InlineData("[file:east.txt] Read the record")]
    [InlineData("Read EAST.txt.")]
    public async Task StartsEachLookupOnItsAssignedFileAfterResumeAsync(string step)
    {
        string[] paths = ["west.txt", "east.txt"];
        paths = paths.Select(name => Path.Combine(_root.FullName, name)).ToArray();
        foreach (var path in paths)
        {
            await File.WriteAllTextAsync(path, Path.GetFileName(path));
        }
        var handler = new ScriptedHandler(PLAN, Complete("one", Call("read", "read_file", "{}")),
            Complete("next", Message("East")), Complete("last", Message("Done")));
        using var host = Build(handler);
        await host.StartAsync();
        var engine = host.Services.GetRequiredService<IWorkEngine>();
        var store = host.Services.GetRequiredService<IWorkStore>();
        await engine.StartAsync("lookup", "Read both", paths, false, true, null, default);
        Assert.Throws<InvalidDataException>(() => store.Edit("lookup", ["[file:../other.txt] Read"]));
        Assert.Throws<InvalidDataException>(() => store.Edit("lookup", ["[file:east.txt] "]));
        store.Edit("lookup", [step, "Summarize"]);
        var result = await engine.ContinueAsync("lookup", false, null, default);
        var read = Assert.Single(result.Evidence[0].Sources);
        Assert.Equal("east.txt", read.Origin);
        Assert.True(read.Covers("east.txt"));
        Assert.False(read.Covers("west.txt"));
        Assert.Contains("east.txt", read.Excerpt);
        Assert.DoesNotContain("west.txt", read.Excerpt);
        await host.StopAsync();
    }
}
