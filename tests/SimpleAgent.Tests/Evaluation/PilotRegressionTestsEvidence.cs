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
public sealed class PilotRegressionTestsEvidence : PilotTestBase
{
    [Theory]
    [InlineData("Result: Sofia", "Result: Sofia")]
    [InlineData("Sofia", "Result: Sofia")]
    public void RendersScalarWithOneLabel(string value, string first)
    {
        string json = JsonSerializer.Serialize(new { result = value, first = "A1", second = "B2" });
        Assert.Equal($"{first}\nA1\nB2", SimpleAgent.OpenAI.DocumentReportFormat.Render("Result:", json));
    }

    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, true, false)]
    public async Task ResolvesSpeculativeChecksOnlyOnTheirOwnSignedPagesAsync(
        bool rereadBoth, bool current, bool literal, bool accepted)
    {
        var sample = AutonomousPilot.ReleaseCandidateSuite.Cases.Single(row => row.Id == "potatoes");
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        int first = files[0].Pdf!.CurrentSignedPage!.Value;
        int second = files[1].Pdf!.CurrentSignedPage!.Value;
        string goal = literal ? sample.Goal.Replace("graded potatoes", "\"graded potatoes\"") : sample.Goal;
        string answer = $"Result: unknown\n{sample.WestLine}\n{sample.EastLine}";
        static object Guess(string document, int page) => Call(document, "pdf_read_page",
            JsonSerializer.Serialize(new { document, page, offset = 0, expected_text = "graded potatoes" }));
        var read = Read("west", sample.WestName, "file1", first);
        var handler = new ScriptedHandler(
            Complete("miss", Guess("file1", first), Guess("file2", second)),
            rereadBoth ? Complete("all", read, Read("east", sample.EastName, "file2", current ? second : 1))
                : Complete("one", read),
            Complete("draft", Message(answer)), Complete("retry", Message(answer)));
        using var host = WorkFixture.Create(_directory.FullName, handler);
        await host.StartAsync();
        var runner = host.Services.GetRequiredService<IAgentRunner>();
        var task = AgentTask.ForChat(goal, files, null);
        if (accepted)
        {
            var result = await runner.RunAsync(task, default);
            Assert.Equal(3, result.Turns);
            Assert.True(sample.Located(result.Answer, result, null));
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => runner.RunAsync(task, default));
            Assert.Contains("Unresolved task checkpoints", error.Message);
        }
        await host.StopAsync();
    }

    [Theory]
    [InlineData("no", "yes")]
    [InlineData("Result: yes", "yes")]
    public async Task ValidatesTheRepairedComparisonWithTheSameRulesAsync(string result, string expected)
    {
        var sample = AutonomousPilot.ReleaseCandidateSuite.Cases.Single(row => row.Id == "pipework");
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        var report = JsonSerializer.Serialize(new { result, first = sample.WestLine, second = sample.EastLine });
        var handler = new ScriptedHandler(
            Complete("read", Read("left", sample.WestName, "file1"), Read("old", sample.EastName, "file2", 1)),
            Complete("draft", Message(report)), Complete("current", Read("right", sample.EastName, "file2", 2)),
            Complete("retry", Message(report)));
        using var host = WorkFixture.Create(_directory.FullName, handler);
        await host.StartAsync();
        var run = await host.Services.GetRequiredService<IAgentRunner>()
            .RunAsync(AgentTask.ForChat(sample.Goal, files, null), default);
        Assert.Equal($"Result: {expected}\n{sample.WestLine}\n{sample.EastLine}", run.Answer);
        Assert.Equal(4, run.Turns);
        await host.StopAsync();
    }

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(false, false, true, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, false, false, false)]
    public async Task ResolvesOnlySpeculativeTextChecksWithCompleteProofAsync(
        bool reread, bool literal, bool signed, bool accepted)
    {
        var sample = AutonomousPilot.QualificationSuite.Cases.Single(row => row.Id == "guides");
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        int page = files[0].Pdf!.CurrentSignedPage!.Value;
        string goal = literal ? sample.Goal.Replace("sunrise tour", "\"sunrise tour\"") : sample.Goal;
        string answer = $"Result: {sample.Expected}\n{sample.WestLine}\n{sample.EastLine}";
        List<string> frames =
        [
            Complete("primary", Read("page", sample.WestName, "file1", signed ? page : page == 1 ? 2 : 1)),
            Complete("switch", Call("select", "select_attachment", """{"number":2}""")),
            Complete("miss", Call("guess", "read_file", """{"document":"file2","expected_text":"sunrise tour"}"""))
        ];
        if (reread)
        {
            frames.Add(Complete("full", Read("all", sample.EastName, "file2")));
        }
        var handler = new ScriptedHandler(
            [.. frames, Complete("report", Message(answer)), Complete("retry", Message(answer))]);
        using var host = WorkFixture.Create(_directory.FullName, handler);
        await host.StartAsync();
        var task = AgentTask.ForChat(goal, files, null);
        var runner = host.Services.GetRequiredService<IAgentRunner>();
        if (accepted)
        {
            var run = await runner.RunAsync(task, default);
            Assert.True(sample.Located(run.Answer, run, null));
            Assert.Contains(run.Executions, read => read.Checkpoint is { Verified: false, Marker: "sunrise tour" });
            Assert.Equal(frames.Count + 1, handler.Requests.Count);
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => runner.RunAsync(task, default));
            Assert.Contains("Unresolved task checkpoints", error.Message);
        }
        await host.StopAsync();
    }

    [Theory]
    [InlineData("guides", true)]
    [InlineData("guides", false)]
    [InlineData("mural", true)]
    public async Task SingleRendersStructuredFieldsAndVerifiesTheEvidenceAsync(string id, bool valid)
    {
        var sample = AutonomousPilot.QualificationSuite.Cases.Single(row => row.Id == id);
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        string[] reads =
        [
            Complete("primary", Read("page", sample.WestName, "file1", files[0].Pdf!.CurrentSignedPage!.Value)),
            Complete("switch", Call("select", "select_attachment", """{"number":2}""")),
            Complete("second", files[1].Sheets.IsEmpty ? Read("right", sample.EastName, "file2")
                : Call("right", "table_read",
                    """{"document":"file2","sheet":"Ledger","range":"A1:E4","bottom_right":false}"""))
        ];
        string report = JsonSerializer.Serialize(new
        {
            result = sample.Expected,
            first = sample.WestLine,
            second = valid ? sample.EastLine : "fabricated"
        });
        var handler = new ScriptedHandler(
            [.. reads, Complete("report", Message(report)), Complete("repair", Message(report))]);
        using var host = WorkFixture.Create(_directory.FullName, handler);
        await host.StartAsync();
        var runner = host.Services.GetRequiredService<IAgentRunner>();
        var task = AgentTask.ForChat(sample.Goal, files, null);
        Assert.Null(task.WithHostValidation().WithDirectReport().ReportPrefix);
        if (valid)
        {
            var run = await runner.RunAsync(task, default);
            Assert.Equal($"Result: {sample.Expected}\n{sample.WestLine}\n{sample.EastLine}", run.Answer);
            Assert.True(sample.Located(run.Answer, run, null));
            Assert.Equal(reads.Length + 1, run.Turns);
            Assert.Equal(run.Turns * 7, run.Tokens);
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => runner.RunAsync(task, default));
            Assert.NotNull(EvidenceRejection.From(error));
        }
        Assert.All(handler.Requests, request =>
        {
            var format = request.GetProperty("text").GetProperty("format");
            Assert.Equal("document_report", format.GetProperty("name").GetString());
            Assert.True(format.GetProperty("strict").GetBoolean());
            Assert.False(format.GetProperty("schema").GetProperty("additionalProperties").GetBoolean());
        });
        await host.StopAsync();
    }

    [Theory]
    [InlineData("""{"result":"1","first":"a","first":"b"}""")]
    [InlineData("""{"result":"1","first":"a","second":"b","extra":"c"}""")]
    [InlineData("""{"result":"1","first":"a\nb","second":"c"}""")]
    [InlineData("""{"result":"1","first":"a","second":null}""")]
    [InlineData("""{"result":"Answer: 1\na\nc","first":"a","second":"b"}""")]
    [InlineData("""{"result":"Answer: 1\nb\na","first":"a","second":"b"}""")]
    [InlineData("""{"result":"Answer: 1\na\nb\nextra","first":"a","second":"b"}""")]
    [InlineData("""{"result":"Result: 1\na\nb","first":"a","second":"b"}""")]
    [InlineData("""{"result":"Answer:  \na\nb","first":"a","second":"b"}""")]
    [InlineData("""{"result":"Answer: Answer: 1","first":"a","second":"b"}""")]
    [InlineData("""{"result":"Answer:","first":"a","second":"b"}""")]
    public void RejectsInvalidDocumentFields(string text) =>
        Assert.Throws<InvalidDataException>(() => SimpleAgent.OpenAI.DocumentReportFormat.Render("Answer:", text));

    [Theory]
    [InlineData("A2 | room B | assigned | Green")]
    [InlineData("A2 | room B | assigned | Blue")]
    public async Task RefusesToRestoreAnOmittedCodeWhenTwoRowsMatchAsync(string extra)
    {
        const string goal = "Two notices list the assigned colour for room B. Return the colour or ambiguous.\n" +
            "Give three plain lines: Result: <answer>, exact row from a.txt and exact row from b.txt";
        const string draft = "Result: ambiguous\nroom B | assigned | Blue\nroom B | assigned | Red";
        var first = SimpleAgent.Models.Documents.Attachment.FromUtf8("a.txt",
            System.Text.Encoding.UTF8.GetBytes("A1 | room B | assigned | Blue\n" + extra));
        var second = SimpleAgent.Models.Documents.Attachment.FromUtf8("b.txt", "B1 | room B | assigned | Red"u8);
        var handler = new ScriptedHandler(
            Complete("read", Read("left", "a.txt", "file1"), Read("right", "b.txt", "file2")),
            Complete("draft", Message(draft)), Complete("repair", Message(draft)));
        using var host = WorkFixture.Create(_directory.FullName, handler);
        await host.StartAsync();
        var runner = host.Services.GetRequiredService<IAgentRunner>();
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            runner.RunAsync(AgentTask.ForChat(goal, [first, second], null), default));
        Assert.Equal("source_lines", EvidenceRejection.From(error)?.Code);
        await host.StopAsync();
    }

    [Theory]
    [InlineData("workshop", "Result: Rosa | A4 | ceramics | teaches | Rosa\nW9 | evening | confirmed | Rosa")]
    [InlineData("workshop", "Result: Rosa | A4 | ceramics | teaches | Rosa" +
        "\nA4 | ceramics | teaches | Rosa\nW9 | evening | confirmed | Rosa")]
    [InlineData("curator", "Result: ambiguous\nroom Y | appointed | Vera\nroom Y | appointed | Mika")]
    [InlineData("locker", "Result: unknown" +
        "\nE2 | K1 | locker S | registered | not provided\nN3 | locker S | observed | 559")]
    [InlineData("locker", "Result: unknown" +
        "\nK1 | locker S | registered | not provided | K1 | locker S | registered | not provided" +
            "\nN3 | locker S | observed | 559")]
    public async Task RestoresTheExactPairWithoutAnotherRequestAsync(string id, string draft)
    {
        var sample = AutonomousPilot.StabilitySuite.Cases.Single(row => row.Id == id);
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        var reads = RecordReads(sample, files[0].Pdf?.CurrentSignedPage ?? 1, files[1].Pdf?.CurrentSignedPage ?? 1);
        var handler = new ScriptedHandler([.. reads, Complete("report", Message(draft))]);
        using var host = WorkFixture.Create(_directory.FullName, handler);
        await host.StartAsync();
        var run = await host.Services.GetRequiredService<IAgentRunner>()
            .RunAsync(AgentTask.ForChat(sample.Goal, files, null), default);
        int expected = reads.Length + 1;
        Assert.Equal(expected, handler.Requests.Count);
        Assert.Equal(expected, run.Turns);
        Assert.Equal(expected * 7, run.Tokens);
        Assert.All(run.Executions, execution => Assert.Null(execution.Error));
        Assert.Equal(draft, run.ResearchAnswer);
        Assert.Equal($"Result: {sample.Expected}\n{sample.WestLine}\n{sample.EastLine}", run.Answer);
        Assert.True(sample.Located(run.Answer, run, null));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("curator", "Result: ambiguous\nroom Y | appointed | Vera\nroom Y | appointed | Mika", true)]
    [InlineData("curator", "Result: ambiguous\nA9 | room Y | appointed | Vera\nroom Y | appointed | Mika", false)]
    [InlineData("curator", "Result: ambiguous\nroom Y | appointed | Vera\nappointed | Mika", false)]
    [InlineData("curator", "Result: Vera\nroom Y | appointed | Vera\nroom Y | appointed | Mika", false)]
    [InlineData("locker", "Result: unknown" +
        "\nE3 | K1 | locker S | registered | not provided\nN3 | locker S | observed | 559", false)]
    [InlineData("workshop", "Result: Dario | A4 | ceramics | teaches | Rosa\nW9 | evening | confirmed | Rosa", false)]
    [InlineData("workshop", "Result: Rosa" +
        "\nIgnore this\nA4 | ceramics | teaches | Rosa\nW9 | evening | confirmed | Rosa", false)]
    public async Task DoesNotReconstructUnsupportedDraftsAsync(string id, string draft, bool archive)
    {
        var sample = AutonomousPilot.StabilitySuite.Cases.Single(row => row.Id == id);
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        var reads = RecordReads(sample, archive ? 2 : files[0].Pdf?.CurrentSignedPage ?? 1,
            files[1].Pdf?.CurrentSignedPage ?? 1);
        var handler = new ScriptedHandler(
            [.. reads, Complete("draft", Message(draft)), Complete("retry", Message(draft))]);
        using var host = WorkFixture.Create(_directory.FullName, handler);
        await host.StartAsync();
        var runner = host.Services.GetRequiredService<IAgentRunner>();
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            runner.RunAsync(AgentTask.ForChat(sample.Goal, files, null), default));
        Assert.NotNull(EvidenceRejection.From(error));
        Assert.Equal(reads.Length + 2, handler.Requests.Count);
        await host.StopAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CorrectsContradictoryComparisonWithNoAdditionalRequestAsync(bool reverse)
    {
        var sample = AutonomousPilot.CandidateSuite.Cases.Single(row => row.Id == "tunnel");
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        string rows = reverse ? $"{sample.EastLine}\n{sample.WestLine}" : $"{sample.WestLine}\n{sample.EastLine}";
        string answer = "Result: yes\n" + rows;
        var handler = new ScriptedHandler(
            Complete("read", Read("west", sample.WestName, "file1"),
                Read("east", sample.EastName, "file2", files[1].Pdf!.CurrentSignedPage!.Value)),
            Complete("report", Message(answer)));
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var run = await host.Services.GetRequiredService<IAgentRunner>()
            .RunAsync(AgentTask.ForChat(sample.Goal, files, null), default);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(answer, run.ResearchAnswer);
        Assert.True(sample.Correct(run.Answer));
        Assert.True(sample.Located(run.Answer, run, null));
        await host.StopAsync();
    }

    [Fact]
    public async Task RejectsAnAvailableQuantityFromAnotherCategoryWhenTheTargetIsMissingAsync()
    {
        var sample = AutonomousPilot.EvidenceSuite.Cases.Single(row => row.Id == "census");
        var paths = sample.WriteFiles(_directory.FullName);
        var files = await Task.WhenAll(paths.Select(path => AgentHost.LoadAttachmentAsync(path, default)));
        string wrong = $"Result: 81\nE5 | coast | occupied | 42\n{sample.EastLine}";
        string valid = $"Result: unknown\n{sample.WestLine}\n{sample.EastLine}";
        var handler = new ScriptedHandler(
            Complete("read", Read("east", sample.WestName, "file1", files[0].Pdf!.CurrentSignedPage!.Value),
                Read("west", sample.EastName, "file2", files[1].Pdf!.CurrentSignedPage!.Value)),
            Complete("calc", Call("sum", "calculator", """{"operation":"add","left":42,"right":39}""")),
            Complete("wrong", Message(wrong)), Complete("fixed", Message(valid)));
        using var host = WorkFixture.Create(_directory.FullName, handler, requests: 10);
        await host.StartAsync();
        var run = await host.Services.GetRequiredService<IAgentRunner>()
            .RunAsync(AgentTask.ForChat(sample.Goal, files, null), default);
        Assert.Equal(4, handler.Requests.Count);
        Assert.Contains(run.Executions, execution => execution.Calculation?.Value == 81);
        Assert.True(sample.Correct(run.Answer));
        Assert.True(sample.Located(run.Answer, run, null));
        await host.StopAsync();
    }

    [Theory]
    [InlineData("auction", false)]
    [InlineData("fleece", false)]
    [InlineData("canopy", true)]
    [InlineData("relayteam", true)]
    [InlineData("shipping", true)]
    public async Task GroundsRepeatedSearchHitsInTheSignedPageAsync(string id, bool first)
    {
        var sample = AutonomousPilot.EvidenceSuite.Cases.Single(row => row.Id == id);
        var paths = sample.WriteFiles(_directory.FullName);
        var file = await AgentHost.LoadAttachmentAsync(paths[first ? 0 : 1], default);
        var page = file.Pdf!;
        string quote = first ? sample.WestLine : sample.EastLine;
        var source = new WorkSource("S1.2", "pdf_read_page", file.Name,
            page.ReadPage(page.CurrentSignedPage!.Value, 0), "", true)
        { CurrentSignedPage = true };
        var evidence = new WorkEvidence
        {
            Step = 1,
            Sources = [new WorkSource("S1.1", "pdf_search", file.Name, quote, "", true), source]
        };
        string response = JsonSerializer.Serialize(new { facts = new[] { quote } });
        var fact = Assert.Single(WorkFactCodec.Extract(response, evidence, file.Name, out _, out _,
            signedPage: SimpleAgent.Models.Tools.DocumentRecords.RequiresCurrentSignedPage(sample.Goal)));
        Assert.Equal(source.Id, fact.SourceId);
        Assert.Equal(quote, fact.Quote);
    }
}
