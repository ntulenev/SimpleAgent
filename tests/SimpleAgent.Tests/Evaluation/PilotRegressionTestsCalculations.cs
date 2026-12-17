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
public sealed class PilotRegressionTestsCalculations : PilotTestBase
{
    [Fact]
    public async Task RejectsCorrectDecisionFromSupersededPagesAsync()
    {
        var sample = PilotCase.Mixed.Single(c => c.Id == "permit");
        string[] paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        const string archive = "Result: no\nW1 | night | authorized | Pier 8\nE1 | night | assigned | Pier 6";
        string current = $"Result: no\n{sample.WestLine}\n{sample.EastLine}";
        (string?, string)[] observed = [(sample.WestName, files[0].Pdf!.ReadPage(1, 0)),
            (sample.EastName, files[1].Pdf!.ReadPage(1, 0))];
        Assert.Contains("W1 | night | authorized | Pier 8", observed[0].Item2);
        Assert.Contains("E1 | night | assigned | Pier 6", observed[1].Item2);
        Assert.True(sample.Correct(archive));
        Assert.False(sample.Located(archive, observed));
        Assert.False(sample.Located(current, observed));
    }

    [Fact]
    public void RequiresObservedOperationsAndMatchingInputsEvenWhenTheAnswerIsCorrect()
    {
        var credit = PilotCase.Mixed.Single(c => c.Id == "refund");
        Assert.False(credit.Matches("780 − 329 = 451", credit.Operation!.Value));
        Assert.True(credit.Matches("864 − 329 = 535", credit.Operation.Value));
        var invoice = PilotCase.Fresh.Single(c => c.Id == "invoice");
        var operation = invoice.Operation!.Value;
        Assert.False(invoice.CalculatorVerified(null, null));
        Assert.False(invoice.Matches("21 × 18 = 378", operation));
        Assert.False(invoice.Matches("27 + 14 = 378", operation));
        Assert.False(invoice.Matches("27 × 14 = 31", operation));
        Assert.True(invoice.Matches("14.0 × 27 = 378", operation));
        var share = PilotCase.Fresh.Single(c => c.Id == "allocation");
        Assert.False(share.Matches("9 ÷ 315 = 35", share.Operation!.Value));
        Assert.True(share.Matches("315 ÷ 9 = 35", share.Operation.Value));
    }

    [Theory]
    [InlineData("sequential")]
    [InlineData("parallel")]
    public async Task RecoversLiteralCarrierRowsWithoutAnotherRequestAsync(string mode)
    {
        var sample = PilotCase.Fresh.Single(entry => entry.Id == "route");
        string[] paths = [Path.Combine(_directory.FullName, "west.txt"), Path.Combine(_directory.FullName, "east.txt")];
        await File.WriteAllTextAsync(paths[0], sample.West);
        await File.WriteAllTextAsync(paths[1], sample.East);
        var handler = new ScriptedHandler
        {
            Respond = request => Reply(sample, mode, request, facts: true, literal: true)
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = mode == "parallel" };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, sample.Goal, setup, null, default);
        Assert.Equal(WorkState.Completed, job.State);
        Assert.Equal(6, handler.Requests.Count);
        Assert.Equal(0, job.Repairs);
        Assert.True(job.Evidence[^1].RecoveredRows);
        Assert.True(sample.Correct(job.Results[^1]));
        Assert.True(sample.Located(job.Results[^1], job.Evidence.SelectMany(e => e.Sources)
            .Select(s => ((string?)s.Origin, s.Excerpt))));
        Assert.Equal(["S1.1", "S2.1"], job.Evidence[^1].Claims.Where(c => c.Claim == "Result: Lark")
            .Select(c => c.SourceId));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("sequential")]
    [InlineData("parallel")]
    public async Task RejectsTheRepeatedWestRowFromTheLivePilotAsync(string mode)
    {
        var sample = PilotCase.All.Single(entry => entry.Id == "venue");
        string[] paths = [Path.Combine(_directory.FullName, "west.txt"), Path.Combine(_directory.FullName, "east.txt")];
        await File.WriteAllTextAsync(paths[0], sample.West);
        await File.WriteAllTextAsync(paths[1], sample.East);
        var handler = new ScriptedHandler
        {
            Respond = request => Reply(sample, mode, request, duplicate: true)
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = mode == "parallel" };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, sample.Goal, setup, null, default);
        Assert.Equal(WorkState.NeedsReview, job.State);
        Assert.Equal("Missing evidence from east.txt", job.Error);
        Assert.Equal(1, job.Repairs);
        Assert.Equal(2, job.Rejections);
        Assert.Equal(2, job.Results.Length);
        Assert.True(sample.Correct(job.PendingDraft!.Answer));
        Assert.Throws<InvalidOperationException>(() => job.Export(Path.Combine(_directory.FullName, "report.md")));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("sequential")]
    [InlineData("parallel")]
    public async Task StopsBeforeMultiplyingReturnedUnitsInsteadOfDeliveredUnitsAsync(string mode)
    {
        var sample = PilotCase.Fresh.Single(entry => entry.Id == "invoice");
        string[] paths = [Path.Combine(_directory.FullName, "west.txt"), Path.Combine(_directory.FullName, "east.txt")];
        await File.WriteAllTextAsync(paths[0], sample.West);
        await File.WriteAllTextAsync(paths[1], sample.East);
        var handler = new ScriptedHandler
        {
            Respond = request => Reply(sample, mode, request, facts: true, invoiceOperand: "F1.1")
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = mode == "parallel" };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, sample.Goal, setup, null, default);
        Assert.Equal(WorkState.NeedsReview, job.State);
        Assert.Contains("measure", job.Error);
        Assert.Equal(5, handler.Requests.Count);
        Assert.Equal(2, job.Tools);
        Assert.Equal(2, job.Results.Length);
        Assert.Null(job.PendingDraft);
        await host.StopAsync();
    }

    [Theory]
    [InlineData("sequential", "F1.1", false)]
    [InlineData("parallel", "F1.1", false)]
    [InlineData("sequential", "F1.3", true)]
    [InlineData("parallel", "F1.3", true)]
    public async Task ChecksInvoiceRowsAgainstTheActualEquationAsync(string mode, string operand, bool valid)
    {
        var sample = PilotCase.Fresh.Single(entry => entry.Id == "invoice");
        string[] paths = [Path.Combine(_directory.FullName, "west.txt"), Path.Combine(_directory.FullName, "east.txt")];
        await File.WriteAllTextAsync(paths[0], sample.West);
        await File.WriteAllTextAsync(paths[1], sample.East);
        var handler = new ScriptedHandler
        {
            Respond = request => Reply(sample, mode, request, facts: true, invoiceOperand: operand)
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = mode == "parallel" };
        // Also exercise final citation checks when the question paraphrases the measure.
        string goal = valid ? sample.Goal : "Use west.txt and east.txt to price the shipment.";
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, goal, setup, null, default);
        Assert.Equal(6, handler.Requests.Count);
        Assert.Equal(0, job.Repairs);
        Assert.Equal(valid, sample.CalculatorVerified(null, job));
        Assert.Equal(valid ? WorkState.Completed : WorkState.NeedsReview, job.State);
        if (valid)
        {
            Assert.True(sample.Correct(job.Results[^1]));
        }
        else
        {
            Assert.Equal(WorkValidation.INPUT_MISMATCH, job.Error);
            Assert.Equal("56", job.Results[^1]);
            Assert.Contains(sample.WestLine, job.PendingDraft!.Answer);
            Assert.Throws<InvalidOperationException>(() => job.Export(Path.Combine(_directory.FullName, "bad.md")));
        }
        await host.StopAsync();
    }

    [Theory]
    [InlineData("sequential", "Palm", "Vine | booth certified | Lake")]
    [InlineData("parallel", "Heath", "Vine | booth certified | Lake")]
    [InlineData("parallel", "Palm", "Bud | booth certified | Heath")]
    public async Task ReviewsAnUnsupportedStudioSelectionAsync(string mode, string name, string east)
    {
        var sample = PilotCase.Holdout.Single(entry => entry.Id == "studio");
        var wrong = sample with { Expected = name, EastLine = east };
        string[] paths = [Path.Combine(_directory.FullName, "west.txt"), Path.Combine(_directory.FullName, "east.txt")];
        await File.WriteAllTextAsync(paths[0], sample.West);
        await File.WriteAllTextAsync(paths[1], sample.East);
        var handler = new ScriptedHandler { Respond = request => Reply(wrong, mode, request, facts: true) };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true, Parallel = mode == "parallel" };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, sample.Goal, setup, null, default);
        Assert.Equal(WorkState.NeedsReview, job.State);
        Assert.Equal(WorkValidation.ENTITY_MISMATCH, job.Error);
        Assert.Equal(1, job.Repairs);
        Assert.Equal(2, job.Rejections);
        Assert.Equal(7, job.Requests);
        Assert.Equal(2, job.Results.Length);
        Assert.Throws<InvalidOperationException>(() => job.Export(Path.Combine(_directory.FullName, "bad.md")));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("calculator", true)]
    [InlineData("F3.1", true)]
    [InlineData("S3.1", true)]
    [InlineData("F2.1", false)]
    [InlineData("S4.1", false)]
    public async Task ResolvesOnlySupportedBalanceCitationsAsync(string source, bool valid)
    {
        var sample = PilotCase.Holdout.Single(entry => entry.Id == "balance");
        string[] paths = [Path.Combine(_directory.FullName, "west.txt"), Path.Combine(_directory.FullName, "east.txt")];
        await File.WriteAllTextAsync(paths[0], sample.West);
        await File.WriteAllTextAsync(paths[1], sample.East);
        var handler = new ScriptedHandler
        {
            Respond = request => Reply(sample, "sequential", request, facts: true, calculationSource: source)
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var setup = new WorkSetup { Files = paths, Validate = true };
        var job = await host.Services.GetRequiredService<IWorkEngine>()
            .CreateAsync(sample.Id, sample.Goal, setup, null, default);
        Assert.Equal(valid ? WorkState.Completed : WorkState.NeedsReview, job.State);
        Assert.Equal(valid ? 6 : 7, job.Requests);
        Assert.Equal(valid ? 0 : 1, job.Repairs);
        Assert.True(sample.CalculatorVerified(null, job));
        var evidence = valid ? job.Evidence[^1] : job.PendingDraft!.Evidence;
        Assert.Equal(valid ? "S3.1" : null, evidence.Claims.Single(c => c.Claim == "565").SourceId);
        await host.StopAsync();
    }

    [Fact]
    public void RequiresOneExactCalculatorObservationForAResultAlias()
    {
        static WorkEvidence Saved(int step) => new()
        {
            Step = step,
            Sources = [new($"S{step}.1", "calculator", "formula", "565", "830 - 265 = 565")],
            Facts = [new($"F{step}.1", $"S{step}.1", "565")]
        };
        var assertion = new WorkAssertion("565", "calculator", "565");
        var first = Saved(3);
        Assert.Null(WorkEvidence.SavedCalculation([first, Saved(4)], assertion));
        Assert.Equal("S3.1",
            WorkEvidence.SavedCalculation([first, Saved(4)], assertion with { Source = "F3.1" })?.Value);
        Assert.Null(WorkEvidence.SavedCalculation([first], assertion with { Quote = "56" }));
        Assert.Null(WorkEvidence.SavedCalculation([first with { Facts = [] }], assertion));
        Assert.Null(WorkEvidence.SavedCalculation([first with
        {
            Sources = [first.Sources[0] with { Tool = "read_file" }]
        }], assertion));
    }

    [Theory]
    [InlineData("F1.2", "F2.2", true)]
    [InlineData("west.txt", "east.txt", true)]
    [InlineData("read_file", "read_file", true)]
    [InlineData("F1.1", "F2.2", false)]
    [InlineData("F1.2", "west.txt", false)]
    [InlineData("S1.2", "S2.2", false)]
    public async Task ResolvesSupplierClaimsFromCommittedRowsAsync(string west, string east, bool valid)
    {
        var sample = PilotCase.Structured.Single(entry => entry.Id == "supplier");
        string[] paths = [Path.Combine(_directory.FullName, "west.txt"), Path.Combine(_directory.FullName, "east.txt")];
        await File.WriteAllTextAsync(paths[0], sample.West);
        await File.WriteAllTextAsync(paths[1], sample.East);
        var handler = new ScriptedHandler
        {
            Respond = request => Reply(sample, "sequential", request, facts: true, supplier: (west, east))
        };
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var job = await host.Services.GetRequiredService<IWorkEngine>().CreateAsync(sample.Id, sample.Goal,
            new WorkSetup { Files = paths, Validate = true }, null, default);
        Assert.Equal(valid ? WorkState.Completed : WorkState.NeedsReview, job.State);
        Assert.Equal(valid ? 6 : 7, job.Requests);
        if (valid)
        {
            Assert.Equal(["S1.1", "S2.1"], job.Evidence[^1].Claims.Select(c => c.SourceId));
            Assert.True(sample.Correct(job.Results[^1]));
        }
        await host.StopAsync();
    }

    [Fact]
    public void RejectsAmbiguousAndPartialDocumentFacts()
    {
        const string row = "Mist | Indigo | passed | current";
        static WorkEvidence Read(int step, string file) => new()
        {
            Step = step,
            Sources = [new($"S{step}.1", "read_file", file, row, "", true)],
            Facts = [new($"F{step}.1", $"S{step}.1", row)]
        };
        var first = Read(1, "west.txt");
        var second = Read(2, "east.txt");
        var claim = new WorkAssertion("Indigo", "read_file", row);
        Assert.Null(WorkEvidence.SavedDocument([first, second], claim));
        Assert.Equal("S2.1", WorkEvidence.SavedDocument([first, second], claim with { Source = "F2.1" })?.Value);
        Assert.Null(WorkEvidence.SavedDocument([first], claim with { Quote = "Indigo" }));
        Assert.Null(WorkEvidence.SavedDocument([first with { Sources = [] }], claim));
    }
}
