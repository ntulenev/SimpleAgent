using System.Text;
using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.OpenAI;
using SimpleAgent.Terminal;
using SimpleAgent.Tools;
using Xunit;
using static SimpleAgent.Tests.DocumentResponses;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Logic")]
public sealed class CheckpointTests(ReaderFixture readers) : IClassFixture<ReaderFixture>
{
    [Fact]
    public async Task WrongRowCanBeCorrectedWithinTheSameBudgetAndReplayedAsync()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string file = Path.Combine(dir.FullName, "rack.csv");
            string recording = Path.Combine(dir.FullName, "run.jsonl");
            await File.WriteAllTextAsync(file, "Shelf,Tag\nA,wrong\nB,T99\n");
            var responses = new ScriptedHandler(
                Complete("a", Call("first", ToolNames.TABLE_READ,
                    """{"sheet":"CSV","range":"B2","bottom_right":true}""")),
                Complete("b", Call("second", ToolNames.TABLE_READ,
                    """{"sheet":"CSV","range":"B3","bottom_right":true}""")),
                Complete("c", Message("T99")));
            using var session = new Session(responses, maxTurns: 3);
            var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Last tag?", "--no-web",
                "--file", file, "--record", recording]), default);
            Assert.Equal("T99", result.Answer);
            var mismatch = responses.Requests[1].GetProperty("input")[0].GetProperty("output").GetString();
            Assert.Contains("Retry table_read at B3", mismatch);
            Assert.DoesNotContain("wrong", mismatch);
            using var receipt = JsonDocument.Parse(responses.Requests[2].GetProperty("input")[0]
                .GetProperty("output").GetString()!);
            Assert.Equal("B3 = T99", receipt.RootElement.GetProperty("checkpoint").GetProperty("evidence").GetString());
            var entries = TraceRecording.Read(recording);
            Assert.Contains(entries, e => e.Label == "Checkpoint" && e.Text.StartsWith("Retry · 2"));
            Assert.Contains(entries, e => e.Label == "Checkpoint" && e.Text.StartsWith("Verified · 1"));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task RecoversAPrematureAnswerEvenAfterInterveningSuccessfulCallsAsync()
    {
        var responses = new ScriptedHandler(
            Complete("miss", Call("wrong", ToolNames.TABLE_READ,
                """{"sheet":"CSV","range":"B2","bottom_right":true}""")),
            Complete("lookup", Call("list", ToolNames.TABLE_LIST, "{}")),
            Complete("guess", Message("wrong")),
            Complete("fix", Call("correct", ToolNames.TABLE_READ,
                """{"sheet":"CSV","range":"B3","bottom_right":true}""")),
            Complete("final", Message("T99")));
        using var session = new Session(responses, maxTurns: 5);
        var file = Attachment.FromSheets("rack.csv", [new("CSV", [["Shelf", "Tag"], ["A", "wrong"], ["B", "T99"]])]);
        var result = await session.Runner.RunAsync(new AgentTask("Last tag?", false, file), default);

        Assert.Equal("T99", result.Answer);
        Assert.Equal(5, result.Turns);
        Assert.Equal(35L, result.Tokens);
        Assert.Equal(3, result.Executions.Length);
        Assert.True(result.Executions[^1].Checkpoint!.Verified);
        Assert.Contains("Unresolved checkpoints: 1", responses.Requests[2].GetProperty("instructions").GetString());
        var retry = responses.Requests[3];
        Assert.Equal("guess", retry.GetProperty("previous_response_id").GetString());
        var instruction = Assert.Single(retry.GetProperty("input").EnumerateArray());
        Assert.Equal("developer", instruction.GetProperty("role").GetString());
        Assert.Contains("previous answer was rejected", instruction.GetProperty("content").GetString());
        Assert.Contains("Retrying after an unverified answer", session.Output.ToString());
        Assert.Equal("fix", responses.Requests[4].GetProperty("previous_response_id").GetString());
        Assert.Empty(responses.Requests[4].GetProperty("tools").EnumerateArray());
    }

    [Fact]
    public async Task DoesNotSpendTheLastAnswerTurnOnACheckpointRetryAsync()
    {
        var responses = new ScriptedHandler(Complete("a", Call("read", ToolNames.READ_FILE,
            """{"expected_text":"2024"}""")), Complete("b", Message("Guessed")));
        using var session = new Session(responses, maxTurns: 3);
        var task = new AgentTask("Check 2024", false, Attachment.FromUtf8("report.txt", "2023"u8));
        await Assert.ThrowsAsync<InvalidDataException>(() => session.Runner.RunAsync(task, default));
        Assert.Equal(2, responses.Requests.Count);
    }

    [Fact]
    public async Task UnresolvedYearRejectsASecondGuessAndStateResetsForTheNextTaskAsync()
    {
        var responses = new ScriptedHandler(Complete("a", Call("read", ToolNames.READ_FILE,
            """{"expected_text":"2024"}""")), Complete("b", Message("Guessed")), Complete("c", Message("Again")),
            Complete("d", Message("Done")));
        using var session = new Session(responses);
        var dir = Directory.CreateTempSubdirectory();
        string file = Path.Combine(dir.FullName, "report.txt");
        try
        {
            await File.WriteAllTextAsync(file, "Annual report for 2023");
            var command = Command.Parse(["ask", "Check the 2024 report", "--file", file, "--no-web"]);
            var failure = await Assert.ThrowsAsync<InvalidDataException>(() =>
                session.ConsoleSession.RunAsync(command, default));
            Assert.Contains("Find '2024'", failure.Message);
            Assert.Equal(3, responses.Requests.Count);
            var fresh = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "New task", "--no-web"]), default);
            Assert.Equal("Done", fresh.Answer);
            Assert.DoesNotContain("Unresolved checkpoints",
                responses.Requests[^1].GetProperty("instructions").GetString());
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task LaterPageCanSupplyAMissingMarkerFromTheRequestedReportAsync()
    {
        using var reader = new WebDocumentReader(readers.Downloads, new DocumentHandler(url =>
            Body(Encoding.UTF8.GetBytes($"<p>Report for {url.AbsolutePath.Trim('/')}" +
                "<a href='/2024'>See also</a></p>"), "text/html")));
        var responses = new ScriptedHandler(Complete("a", Call("old", ToolNames.READ_WEB_PAGE,
            """{"url":"https://example.org/2023","find":"Report","expected_text":"2024"}""")),
            Complete("b", Call("new", ToolNames.READ_WEB_PAGE,
            """{"url":"https://example.org/2024","find":"Report","expected_text":"2024"}""")),
            Complete("c", Message("2024")));
        using var session = new Session(responses, documents: reader, pages: reader);
        var run = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Find the 2024 report"]), default);
        Assert.False(run.Executions[0].Checkpoint!.Verified);
        Assert.Equal("https://example.org/2024", run.Executions[1].Checkpoint!.Source);
        Assert.StartsWith("2024", run.Executions[1].Checkpoint!.Evidence);
    }

    [Theory]
    [InlineData("D3")]
    [InlineData("B0")]
    public void RejectedTargetedReadLeavesTheCornerUnverified(string range)
    {
        var file = Attachment.FromSheets("rack.xlsx", [new("Rack", [["a", "b"], ["c", "secret"]])]);
        string args = JsonSerializer.Serialize(new { sheet = "Rack", range, bottom_right = true });
        var result = new Toolbox().Execute(new(new("cell"), ToolNames.TABLE_READ, args), file);
        Assert.False(result.Checkpoint!.Verified);
        Assert.Contains("Retry table_read at B2", result.Error);
        Assert.DoesNotContain("secret", result.Output);
    }

    [Theory]
    [InlineData("end of page", false)]
    [InlineData("2024", true)]
    public void PdfChecksOnlyPageContentAndRetainsThePhysicalLocator(string marker, bool found)
    {
        var file = Attachment.FromPdf("annual.pdf", new PdfTextDocument(["Annual report for 2024"]));
        string args = JsonSerializer.Serialize(new { page = 1, offset = 0, expected_text = marker });
        var result = new Toolbox().Execute(new(new("pdf"), ToolNames.PDF_READ_PAGE, args), file);
        Assert.Equal(found, result.Checkpoint!.Verified);
        Assert.Contains("annual.pdf · Page 1/1", result.Checkpoint.Source);
    }

    [Fact]
    public void GroupChecksPreserveTiesAndHandleMissingValues()
    {
        Assert.Null(TaskCheckpoint.ForGroups("Data", "Highest sum", new Dictionary<string, decimal?>()));
        var groups = new Dictionary<string, decimal?> { ["empty"] = null, ["A"] = -2, ["B"] = -2, ["C"] = -3 };
        Assert.Equal("2 groups tied at -2 · A, B", TaskCheckpoint.ForGroups("Data", "Highest sum", groups)!.Evidence);
        Assert.Throws<FormatException>(() => TaskCheckpoint.ForText(new string('x', 101), "file", "text"));
    }
}
