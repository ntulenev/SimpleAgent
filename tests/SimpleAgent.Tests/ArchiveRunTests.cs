using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Tools;
using Xunit;

namespace SimpleAgent.Tests;

public sealed partial class RunTests
{
    [Fact]
    public async Task OpensOnlyRequestedFilesAndPublishesHandlesOnTheNextTurnAsync()
    {
        const string note = """{"path":"release-note.txt"}""";
        const string baseline = """{"path":"archive/2023.csv"}""";
        const string approved = """{"path":"releases/ledger-B.xlsx"}""";
        var left = new { document = "zip2", sheet = "CSV", range = (string?)null, key_column = "Region",
            value_column = "Net sales" };
        var right = new { document = "zip3", sheet = "Annual sales", range = (string?)null, key_column = "Region",
            value_column = "Net sales" };
        string compare = JsonSerializer.Serialize(new { left, right, percentage = false, descending = true, limit = 1 });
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
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Compare", "--file", file, "--no-web"]),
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
