using SimpleAgent.Hosting;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Entities;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using SimpleAgent.Terminal;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class ToolTraceTests
{
    [Fact]
    public async Task DocumentDetailsKeepTheirOrderAndReplayWithTheObservedSourceAsync()
    {
        var source = new SourceCitation("Snapshot", "https://archive.example.org/item");
        var capture = new ArchivedPage(new Uri("https://example.org/original"), DateTimeOffset.UnixEpoch,
            new WebPageExcerpt(source, "first\n\nsecond"));
        var page = new WebPageExcerpt(new SourceCitation("Live", "https://example.org/live"),
            " Heading · one · two \n plain ");
        var results = new[]
        {
            ToolExecution.FromArchivedPage(Call(ToolNames.READ_ARCHIVED_PAGE), capture),
            ToolExecution.FromPage(Call(ToolNames.INTERACT_WEB_PAGE), page),
            ToolExecution.FromArchiveList(Call(ToolNames.ARCHIVE_LIST), "one.txt\ntwo.txt"),
            ToolExecution.FromOcr(Call(ToolNames.OCR_READ), "image\nline one\nline two"),
            ToolExecution.Failed(Call(ToolNames.ARCHIVE_OPEN), "unavailable")
        };

        var entries = await RecordAndReplayAsync(results);
        Assert.Equal(new[]
        {
            ("Snapshot", "1970-01-01 00:00:00Z"), ("Evidence", "first"), ("Evidence", "second"),
            ("Heading", "one · two"), ("Page", "plain"), ("ZIP entry", "one.txt"), ("ZIP entry", "two.txt"),
            ("OCR", "image"), ("Evidence", "line one"), ("Evidence", "line two"), ("Tool error", "unavailable")
        }, Details(entries));
        Assert.Equal(["Snapshot  https://archive.example.org/item", "Live  https://example.org/live"],
            entries.Where(entry => entry.Kind == TraceKind.Summary && entry.Label == "Source")
                .Select(entry => entry.Text));
    }

    [Fact]
    public async Task RecordingHidesRepliesLimitsPreviewsAndKeepsFullQueryRowsAsync()
    {
        string payload = new('x', 200);
        var sheet = new TableSheet("Data", [["Key", "Note"], ["one", "two"]]);
        var query = new WorksheetQuery("SELECT * FROM t1", [new(sheet, CellRange.Resolve(null, 2, 2), "Data!A1:B2")]);
        var rows = new WorksheetQueryResult(["Key", "Note"], [[payload, null]], true);
        var entries = await RecordAndReplayAsync(
            ToolExecution.FromClarification(Call(ToolNames.ASK_USER), "private reply"),
            ToolExecution.FromTable(Call(ToolNames.TABLE_JOIN), " \tA\n" + payload, "matches"),
            ToolExecution.FromQuery(Call(ToolNames.DATA_QUERY), "wire result", query, rows));

        Assert.Equal(new[]
        {
            ("Result", "User reply received"), ("Join", "matches"), ("Result", "A " + new string('x', 178) + "…"),
            ("Input t1", "Data!A1:B2"), ("SQL", "SELECT * FROM t1"), ("Columns", "Key | Note"),
            ("Row", payload + " | NULL"), ("Rows", "1 returned · more rows available")
        }, Details(entries));
        Assert.DoesNotContain(entries, entry => entry.Text.Contains("private reply", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, "25%")]
    [InlineData(false, "2")]
    public void ComparisonFormatsTheObservedChangeAfterTheJoinCounts(bool percentage, string expected)
    {
        var range = CellRange.Resolve(null, 2, 2);
        var left = new TableSheet("Before", [["Key", "Qty"], ["A", "8"]]);
        var right = new TableSheet("After", [["Key", "Qty"], ["A", "10"]]);
        var comparison = TableComparison.Rank(new(left, range, "Key", "Qty"), new(right, range, "Key", "Qty"),
            percentage, true, 1);
        var result = ToolExecution.FromComparison(Call(ToolNames.TABLE_COMPARE), "wire", "Before → After", comparison);

        Assert.Equal<TraceDetail>([
            new("Table", "Before → After"),
            new("Join", "1 matched · 0 left only · 0 right only · 0 undefined"),
            new("Rank 1", $"A · B2 = 8 → B2 = 10 · change {expected}")
        ], ToolTrace.Details(result));
    }

    [Fact]
    public void ResolutionPreservesTheObservedPropertyCitation()
    {
        var call = Call(ToolNames.ENTITY_LOOKUP);
        var item = new EntityItem(new("Q42"), "Douglas Adams", "writer");
        var decision = EntityResolution.Match(item.Label, EntityLookupResult.Candidates([item]));
        var lookup = EntityLookupResult.Relations(item, EntityProperty.Parse("occupation"), [], 0);
        var result = ToolExecution.FromResolution(call, decision, ToolExecution.FromEntity(call, lookup));

        Assert.Same(lookup.Source, result.DocumentSource);
        Assert.Equal("https://www.wikidata.org/wiki/Q42#P106", result.DocumentSource!.Url);
        Assert.Equal($"{decision.Output}\n{lookup.Output}", result.Output);
        Assert.Equal(["Resolved", "Selected", "Statements"], ToolTrace.Details(result).Select(row => row.Label));
        Assert.Throws<ArgumentException>(() => ToolExecution.FromResolution(call, decision, null));
    }

    [Fact]
    public async Task ResolutionPrecedesReadFailureWithoutDuplicatingTheModelOutputAsync()
    {
        var call = Call(ToolNames.ENTITY_LOOKUP);
        var item = new EntityItem(new("Q42"), "Douglas Adams", "writer");
        var decision = EntityResolution.Match(item.Label, EntityLookupResult.Candidates([item]));
        var result = ToolExecution.FromResolution(call, decision, ToolExecution.Failed(call, "offline"));

        Assert.Equal("Resolved: Douglas Adams (Q42) · writer\nTool error: offline", result.Output);
        Assert.Equal("offline", result.Error);
        Assert.Null(result.DocumentSource);
        Assert.Equal(new[] { ("Resolved", "Douglas Adams (Q42) · writer"), ("Tool error", "offline") },
            Details(await RecordAndReplayAsync(result)));
    }

    private static FunctionCall Call(string name) => new(new(name), name, "{}");

    private static IEnumerable<(string Label, string Text)> Details(IEnumerable<TraceEntry> entries) =>
        entries.Where(entry => entry.Kind == TraceKind.Detail &&
            entry.Label is not (TraceComparison.PROMPTS or "Available tools" or "Arguments" or "Returned"))
            .Select(entry => (entry.Label, entry.Text));

    private static async Task<IReadOnlyList<TraceEntry>> RecordAndReplayAsync(params ToolExecution[] results)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string log = Path.Combine(directory.FullName, "run.jsonl");
            var command = Command.Parse(["ask", "Read.", "--record", log]);
            using var live = new StringWriter();
            var trace = Session.CreateTrace(Session.CreateConsole(live));
            trace.Begin(command, new AgentTask(command.Question, true, null), "fixture");
            foreach (var result in results)
            {
                trace.ToolStarted(result.Call);
                trace.ToolFinished(result);
            }

            var turn = new ModelTurn(new("turn"), results.Select(r => r.Call), "", [], null);
            var final = new ModelTurn(new("final"), [], "Done.", [], null);
            trace.Finish(new RunResult(final, [new ToolContinuation(turn, results)]));

            using var playback = new StringWriter();
            await new TraceDisplay(Session.CreateConsole(playback)).ReplayAsync(log, default);
            Assert.Equal(live.ToString().Replace("LIVE  ·", "OFFLINE REPLAY  ·")
                .Replace("✓ Completed", "✓ Replayed (recorded totals)"), playback.ToString());
            var entries = TraceRecording.Read(log);
            Assert.Equal(results.Length, entries.Count(entry => entry.Label == "Returned"));
            return entries;
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
