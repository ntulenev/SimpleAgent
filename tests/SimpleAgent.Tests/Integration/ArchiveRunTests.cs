using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Tools;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class ArchiveRunTests
{
    [Fact]
    public async Task InspectsOnlySelectedMembersAndRelaxesSequentialCallsAsTheBudgetTightensAsync()
    {
        var responses = new ScriptedHandler(
            Complete("a", Call("list", ToolNames.ARCHIVE_LIST, "{}")),
            Complete("b", Call("note", ToolNames.ARCHIVE_OPEN, """{"path":"signed-release.txt","inspect":true}""")),
            Complete("c", Call("repeat", ToolNames.ARCHIVE_OPEN, """{"path":"signed-release.txt","inspect":false}""")),
            Complete("d", Call("bad", ToolNames.ARCHIVE_OPEN, """{"path":"revision/A.csv","inspect":"yes"}""")),
            Complete("e", Call("csv", ToolNames.ARCHIVE_OPEN, """{"path":"revision/B.csv","inspect":true}"""),
                Call("json", ToolNames.ARCHIVE_OPEN, """{"path":"clocks/L6.json","inspect":true}""")),
            Complete("f", Message("S8")));
        using var session = new Session(responses, maxTurns: 10);
        var file = Path.Combine(AppContext.BaseDirectory, "long-workflows", "roster.zip");
        var run = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Shift?", "--file", file, "--no-web"]),
            default);
        var first = responses.Requests[0];
        var open = first.GetProperty("tools").EnumerateArray()
            .Single(tool => tool.GetProperty("name").GetString() == ToolNames.ARCHIVE_OPEN);
        Assert.Contains("inspect", open.GetProperty("parameters").GetProperty("required")
            .EnumerateArray().Select(property => property.GetString()));
        Assert.False(first.GetProperty("parallel_tool_calls").GetBoolean());
        Assert.Contains("ZIP slots remaining: 6", first.GetProperty("instructions").GetString());
        Assert.Contains("revision B, station 14", run.Executions[1].Output);
        Assert.DoesNotContain("station 14", run.Executions[2].Output);
        Assert.NotNull(run.Executions[3].Error);
        var batch = responses.Requests[4];
        Assert.False(batch.TryGetProperty("parallel_tool_calls", out _));
        Assert.Contains("ZIP slots remaining: 5", batch.GetProperty("instructions").GetString());
        Assert.StartsWith("zip2 · revision/B.csv · sheet=CSV", run.Executions[4].Output);
        Assert.Contains("14,S8", run.Executions[4].Output);
        Assert.StartsWith("zip3 · clocks/L6.json · sheet=$/duty", run.Executions[5].Output);
        var next = responses.Requests[5];
        Assert.Contains("ZIP slots remaining: 3", next.GetProperty("instructions").GetString());
        Assert.Contains("Several tables are ready", next.GetProperty("instructions").GetString());
        Assert.Equal("medium", next.GetProperty("reasoning").GetProperty("effort").GetString());
        Assert.Equal("low", batch.GetProperty("reasoning").GetProperty("effort").GetString());
        Assert.All(responses.Requests, request =>
            Assert.DoesNotContain("station 14", request.GetProperty("instructions").GetString()));
    }

    [Fact]
    public async Task OpensOnlyRequestedFilesAndPublishesHandlesOnTheNextTurnAsync()
    {
        const string note = """{"path":"release-note.txt"}""";
        const string baseline = """{"path":"archive/2023.csv"}""";
        const string approved = """{"path":"releases/ledger-B.xlsx"}""";
        var left = new
        {
            document = "zip2",
            sheet = "CSV",
            range = (string?)null,
            key_column = "Region",
            value_column = "Net sales"
        };
        var right = new
        {
            document = "zip3",
            sheet = "Annual sales",
            range = (string?)null,
            key_column = "Region",
            value_column = "Net sales"
        };
        string compare = JsonSerializer.Serialize(new
        {
            left,
            right,
            percentage = false,
            descending = true,
            limit = 1
        });
        var responses = new ScriptedHandler(
            Complete("a", Call("list", ToolNames.ARCHIVE_LIST, "{}"), Call("note", ToolNames.ARCHIVE_OPEN, note),
                Call("early", ToolNames.READ_FILE, """{"document":"zip1"}""")),
            Complete("b", Call("read", ToolNames.READ_FILE, """{"document":"zip1"}"""),
                Call("old", ToolNames.ARCHIVE_OPEN, baseline), Call("final", ToolNames.ARCHIVE_OPEN, approved)),
            Complete("c", Call("repeat", ToolNames.ARCHIVE_OPEN, approved),
                Call("compare", ToolNames.TABLE_COMPARE, compare),
                Call("headers", ToolNames.TABLE_LIST, """{"document":"zip3"}""")), Complete("d", Message("East")));
        using var session = new Session(responses);
        var file = Path.Combine(AppContext.BaseDirectory, "archives", "sales-reports.zip");
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask",
            "Compare", "--file", file, "--no-web"]),
            default);
        Assert.Contains("releases/ledger-A.csv", result.Executions[0].Output);
        Assert.NotNull(result.Executions[2].Error);
        Assert.Contains("approved 2024 figures", result.Executions[3].Output);
        Assert.Equal(result.Executions[5].Output, result.Executions[6].Output);
        Assert.Equal("East", Assert.Single(result.Executions[7].Comparison!.Rows).Key);
        using var listing = JsonDocument.Parse(result.Executions[8].Output);
        Assert.Equal("Net sales", listing.RootElement[0].GetProperty("headers")[1].GetString());
        Assert.DoesNotContain(result.Executions, item => item.OpenedMember == "releases/ledger-A.csv");
        Assert.Contains("Opened  zip3 · releases/ledger-B.xlsx", session.Output.ToString());
    }
}
