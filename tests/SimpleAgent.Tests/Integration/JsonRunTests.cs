using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Tools;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class JsonRunTests
{
    [Fact]
    public async Task QueriesPaidOrdersFromTheListedArrayWithoutSendingTheRawAttachmentAsync()
    {
        const string sql = """
            SELECT customer, SUM(CAST(amount AS INTEGER)) AS total FROM t1
            WHERE status='paid' AND date >= '2024-03-01' AND date < '2024-04-01'
            GROUP BY customer ORDER BY total DESC LIMIT 1
            """;
        var args = JsonSerializer.Serialize(new
        {
            sources = new[] { new { document = "local",
            sheet = "$/sales/orders", range = (string?)null } },
            sql
        });
        var responses = new ScriptedHandler(
            Complete("a", Call("list", ToolNames.JSON_LIST, """{"document":"local"}""")),
            Complete("b", Call("query", ToolNames.DATA_QUERY, args)), Complete("c", Message("Rowan, 572")));
        using var session = new Session(responses);
        string file = Path.Combine(AppContext.BaseDirectory, "json", "orders.json");
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Who spent the most in March?",
            "--file", file, "--no-web"]), default);

        Assert.All(result.Executions, tool => Assert.Null(tool.Error));
        var query = result.Executions[^1];
        Assert.Equal<string?>(["Rowan", "572"], Assert.Single(query.QueryResult!.Rows));
        Assert.Contains("72 JSON records", Assert.Single(query.Query!.Sources).Origin);
        Assert.DoesNotContain("refunded", string.Join(" ", responses.Requests.Select(payload => payload.GetRawText())));
        Assert.Contains("$/sales/orders", session.Output.ToString());
    }

    [Fact]
    public async Task JoinsArchivedJsonToCsvWithTurnScopedHandlesAndObservableEvidenceAsync()
    {
        const string sql = """
            SELECT city, COUNT(*) AS late FROM t1 JOIN t2 USING (warehouse)
            WHERE delivered > promised GROUP BY city ORDER BY late DESC LIMIT 1
            """;
        var sources = new[] { new { document = "zip1", sheet = "$/log/deliveries", range = (string?)null },
            new { document = "zip2", sheet = "CSV", range = (string?)null } };
        string args = JsonSerializer.Serialize(new { sources, sql });
        var responses = new ScriptedHandler(
            Complete("a", Call("json", ToolNames.ARCHIVE_OPEN, """{"path":"dispatch/deliveries.json"}"""),
                Call("csv", ToolNames.ARCHIVE_OPEN, """{"path":"directory/warehouses.csv"}"""),
                Call("early", ToolNames.JSON_LIST, """{"document":"zip1"}""")),
            Complete("b", Call("list", ToolNames.JSON_LIST, """{"document":"zip1"}"""),
                Call("wrong", ToolNames.JSON_LIST, """{"document":"zip2"}""")),
            Complete("c", Call("query", ToolNames.DATA_QUERY, args)), Complete("d", Message("York, 12")));
        using var session = new Session(responses);
        string file = Path.Combine(AppContext.BaseDirectory, "json", "deliveries.zip");
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Which city had most late deliveries?",
            "--file", file, "--no-web"]), default);

        Assert.NotNull(result.Executions[2].Error);
        Assert.Null(result.Executions[3].Error);
        Assert.NotNull(result.Executions[4].Error);
        var definition = responses.Requests[1].GetProperty("tools").EnumerateArray()
            .Single(item => item.GetProperty("name").GetString() == ToolNames.JSON_LIST);
        var handles = definition.GetProperty("parameters").GetProperty("properties").GetProperty("document")
            .GetProperty("enum").EnumerateArray();
        Assert.Equal("zip1", Assert.Single(handles).GetString());
        var query = result.Executions[^1];
        Assert.Equal<string?>(["York", "12"], Assert.Single(query.QueryResult!.Rows));
        string trace = session.Output.ToString();
        Assert.Contains("$/log/deliveries", trace);
        Assert.Contains("67 records", trace);
        Assert.Contains("id | warehouse | promised | delivered", trace);
        Assert.Contains("directory/warehouses.csv", trace);
        Assert.Contains("York | 12", trace);
    }
}
