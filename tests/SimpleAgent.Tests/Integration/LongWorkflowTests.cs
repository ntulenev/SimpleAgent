using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class LongWorkflowTests
{
    [Fact]
    public async Task ResolvesShiftAndBreakBeforeSubtractingFromActualElapsedTimeAsync()
    {
        var run = await RunAsync("night-roster",
            Complete("a", ListArchive()),
            Complete("b", Open("signed-release.txt")),
            Complete("c", Read("zip1")),
            Complete("d", Open("revision/B.csv")),
            Complete("e", Query("shift", "SELECT shift FROM t1 WHERE station='14'", ("zip2", "CSV"))),
            Complete("f", Open("shifts/S8.txt"), Open("operators.csv"), Open("breaks.csv")),
            Complete("g", Read("zip3")),
            Complete("h", Open("clocks/L6.json"), Query("staff",
                "SELECT surname, unpaid_minutes FROM t1 JOIN t2 USING(grade) WHERE code='J2'",
                ("zip4", "CSV"), ("zip5", "CSV"))),
            Complete("i", Call("index", ToolNames.JSON_LIST, """{"document":"zip6"}""")),
            Complete("j", Query("clock", "SELECT start, end FROM t1 WHERE status='posted'", ("zip6", "$/duty"))),
            Complete("k", Call("elapsed", ToolNames.DATE_MATH, JsonSerializer.Serialize(new
            {
                operation = "elapsed",
                start = "2025-03-30T00:45",
                end = "2025-03-30T05:15",
                start_zone = "Europe/Berlin",
                end_zone = "Europe/Berlin"
            }))),
            Complete("l", Calculate("multiply", 3.5m, 60)),
            Complete("m", Calculate("subtract", 210, 25)),
            Complete("n", EvaluationAnswer("Vega, 185")));

        Assert.Contains("revision B, station 14", Find(run, "zip1").Output);
        Assert.Equal("S8", Assert.Single(Row(run, "shift")));
        Assert.Contains("Operator J2. Clock log L6", Find(run, "zip3").Output);
        Assert.Equal<string?>(["Vega", "25"], Row(run, "staff"));
        Assert.Equal<string?>(["2025-03-30T00:45", "2025-03-30T05:15"], Row(run, "clock"));
        Assert.Contains("Elapsed: 3.5 h", Find(run, "elapsed").Output);
        Assert.Equal(210, run.Executions[^2].Calculation!.Value);
        Assert.Equal(185, run.Executions[^1].Calculation!.Value);
    }

    [Fact]
    public async Task RanksClearedLinesAndAppliesTheReferencedTariffWithoutIntermediateRoundingAsync()
    {
        const string sql = """
            SELECT id, slip, SUM(CAST(pieces AS INTEGER)) AS total FROM t1 JOIN t2 USING(id)
            WHERE state='cleared' GROUP BY id, slip ORDER BY total DESC LIMIT 1
            """;
        var run = await RunAsync("freight-invoice",
            Complete("a", ListArchive()),
            Complete("b", Open("bulletin.txt")),
            Complete("c", Read("zip1")),
            Complete("d", Open("manifests/D.csv"), Open("register.csv")),
            Complete("e", Query("winner", sql, ("zip2", "CSV"), ("zip3", "CSV"))),
            Complete("f", Open("slips/P3.txt")),
            Complete("g", Read("zip4")),
            Complete("h", Open("rates/B.txt"), Calculate("subtract", 46, 6)),
            Complete("i", Read("zip5"), Call("mass", ToolNames.UNIT_CONVERT, """{"value":40,"from":"lb","to":"kg"}""")),
            Complete("j", Calculate("multiply", 18.1436948m, 3.75m)),
            Complete("k", Calculate("add", 68.0388555m, 8.50m)),
            Complete("l", EvaluationAnswer("K17, 76.54")));

        Assert.Contains("manifest D, cleared", Find(run, "zip1").Output);
        Assert.Equal<string?>(["K17", "P3", "15"], Row(run, "winner"));
        Assert.Contains("46 lb including 6 lb of tare. Use rate card B", Find(run, "zip4").Output);
        Assert.Contains("3.75 dollars per kilogram plus 8.50", Find(run, "zip5").Output);
        Assert.Equal(18.1436948m, Find(run, "mass").Conversion!.Value);
        Assert.Equal(68.0388555m, run.Executions[^2].Calculation!.Value);
        Assert.Equal(76.54m, decimal.Round(run.Executions[^1].Calculation!.Value, 2));
    }

    [Fact]
    public async Task AggregatesSalesAndRefundsSeparatelyBeforePoolingOutletBalancesAsync()
    {
        const string sql = """
            WITH sales AS (SELECT outlet, SUM(CAST(amount AS INTEGER)) AS gross FROM t1
                           WHERE state='posted' GROUP BY outlet),
            refunds AS (SELECT outlet, SUM(CAST(amount AS INTEGER)) AS paid FROM t2
                        WHERE state='approved' GROUP BY outlet)
            SELECT branch, schedule, SUM(gross - COALESCE(paid, 0)) AS balance
            FROM sales LEFT JOIN refunds USING(outlet) JOIN t3 USING(outlet)
            GROUP BY branch, schedule ORDER BY balance DESC LIMIT 1
            """;
        var run = await RunAsync("branch-rebate",
            Complete("a", ListArchive()),
            Complete("b", Open("circular.txt")),
            Complete("c", Read("zip1")),
            Complete("d", Open("ledgers/R2.csv"), Open("refunds.json"), Open("directory.csv")),
            Complete("e", Call("index", ToolNames.JSON_LIST, """{"document":"zip3"}""")),
            Complete("f", Query("balance", sql, ("zip2", "CSV"), ("zip3", "$/audit/refunds"), ("zip4", "CSV"))),
            Complete("g", Open("schedules/F.txt")),
            Complete("h", Read("zip5")),
            Complete("i", Calculate("divide", 840, 60)),
            Complete("j", Calculate("multiply", 14, 6)),
            Complete("k", EvaluationAnswer("Juniper, 84")));

        Assert.Contains("ledger R2", Find(run, "zip1").Output);
        Assert.Equal<string?>(["Juniper", "F", "840"], Row(run, "balance"));
        Assert.Contains("6 credits for every full block of 60", Find(run, "zip5").Output);
        Assert.Equal(14, run.Executions[^2].Calculation!.Value);
        Assert.Equal(84, run.Executions[^1].Calculation!.Value);
    }

    private static async Task<RunResult> RunAsync(string id, params string[] turns)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "long-workflows");
        var row = File.ReadLines(Path.Combine(directory, "metadata.jsonl"))
            .Select(line => JsonSerializer.Deserialize<Dictionary<string, string>>(line)!)
            .Single(item => item["task_id"] == id);
        var transport = new ScriptedHandler(turns);
        using var session = new Session(transport, maxTurns: turns.Length);
        var file = await AgentHost.LoadAttachmentAsync(Path.Combine(directory, row["file_name"]), default);
        var task = new AgentTask(row["Question"], false, file, answerOnly: true);
        var run = await session.Runner.RunAsync(task, default);
        Assert.Equal(row["Final answer"], run.Answer);
        Assert.Equal(turns.Length, run.Turns);
        Assert.All(run.Executions, item => Assert.Null(item.Error));
        Assert.Equal(row["Question"], transport.Requests[0].GetProperty("input").GetString());
        Assert.Empty(transport.Requests[^1].GetProperty("tools").EnumerateArray());
        Assert.All(transport.Requests, request => Assert.DoesNotContain(row["Final answer"], request.GetRawText()));
        return run;
    }

    private static ToolExecution Find(RunResult run, string id) =>
        Assert.Single(run.Executions, item => item.Call.Id.Value == id);

    private static IReadOnlyList<string?> Row(RunResult run, string id) =>
        Assert.Single(Find(run, id).QueryResult!.Rows);

    private static object ListArchive() => Call("list", ToolNames.ARCHIVE_LIST, "{}");

    private static object Open(string path) =>
        Call(path, ToolNames.ARCHIVE_OPEN, JsonSerializer.Serialize(new { path }));

    private static object Read(string document) => Call(document, ToolNames.READ_FILE,
        JsonSerializer.Serialize(new { document, expected_text = (string?)null }));

    private static object Calculate(string operation, decimal left, decimal right) =>
        Call(operation, ToolNames.CALCULATOR, JsonSerializer.Serialize(new { operation, left, right }));

    private static object Query(string id, string sql, params (string Document, string Sheet)[] tables)
    {
        var sources = tables.Select(t => new { document = t.Document, sheet = t.Sheet, range = (string?)null });
        return Call(id, ToolNames.DATA_QUERY, JsonSerializer.Serialize(new { sources, sql }));
    }
}
