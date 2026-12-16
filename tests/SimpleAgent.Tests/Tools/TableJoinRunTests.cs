using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Tools")]
public sealed class TableJoinRunTests
{
    [Fact]
    public async Task JoinsArchivedOrdersWithCarriersAndCountsOverdueDeliveriesAsync()
    {
        var left = new
        {
            document = "zip1",
            sheet = "CSV",
            range = (string?)null,
            key_column = "OrderId",
            columns = new[] { "DeliveredOn" }
        };
        var right = new
        {
            document = "zip2",
            sheet = "Shipments",
            range = (string?)null,
            key_column = "OrderId",
            columns = new[] { "Carrier" }
        };
        var query = new
        {
            filters = new[] { new { column = "left.DeliveredOn", op = "gt", value = "2024-06-01" } },
            operation = "count",
            value_column = (string?)null,
            group_by = "right.Carrier"
        };
        string args = JsonSerializer.Serialize(new { left, right, query });
        var responses = new ScriptedHandler(
            Complete("a", Call("orders", ToolNames.ARCHIVE_OPEN, """{"path":"orders.csv"}"""),
                Call("carriers", ToolNames.ARCHIVE_OPEN, """{"path":"shipments.xlsx"}"""),
                Call("early", ToolNames.TABLE_JOIN, args)),
            Complete("b", Call("join", ToolNames.TABLE_JOIN, args)), Complete("c", Message("Kestrel, 3")));
        using var session = new Session(responses);
        var file = Path.Combine(AppContext.BaseDirectory, "archives", "deliveries.zip");
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Count late orders", "--file", file,
            "--no-web"]), default);

        Assert.NotNull(result.Executions[2].Error);
        var joined = result.Executions[3];
        Assert.Null(joined.Error);
        using var json = JsonDocument.Parse(joined.Output);
        var totals = json.RootElement.GetProperty("result").GetProperty("values").EnumerateArray()
            .ToDictionary(item => item.GetProperty("group").GetString()!, item => item.GetProperty("value").GetInt32());
        Assert.Equal(3, totals["Kestrel"]);
        Assert.Equal(1, totals["Larch"]);
        Assert.Contains("zip1/CSV!A1:B9 (OrderId)", joined.TableSummary);
        Assert.Contains("zip2/Shipments!A1:B9 (OrderId)", joined.TableSummary);
        Assert.Contains("7 matched · 1 left only · 1 right only · 4 after filters", joined.TableSummary);
        var check = Assert.IsType<TaskCheckpoint>(joined.Checkpoint);
        Assert.True(check.Verified);
        Assert.Equal("Highest count by right.Carrier · left.DeliveredOn gt 2024-06-01", check.Requirement);
        Assert.Equal("Kestrel = 3", check.Evidence);
        Assert.Contains("zip1/CSV!A1:B9 (OrderId) × zip2/Shipments!A1:B9 (OrderId)", check.Source);
        Assert.Contains("Checkpoint", session.Output.ToString());
    }
}
