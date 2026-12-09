using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Tools;
using Xunit;

namespace SimpleAgent.Tests;

public sealed partial class RunTests
{
    [Fact]
    public async Task FindsConsecutiveCalendarMonthsAcrossAYearBoundaryAsync()
    {
        const string sql = """
            WITH months AS (
              SELECT DISTINCT Customer, date(OrderDate, 'start of month') AS month FROM t1
            ), numbered AS (
              SELECT Customer, month, ROW_NUMBER() OVER (PARTITION BY Customer ORDER BY month) AS position
              FROM months
            )
            SELECT Customer, COUNT(*) AS streak FROM numbered
            GROUP BY Customer, date(month, '-' || position || ' months')
            ORDER BY streak DESC, Customer LIMIT 1
            """;
        var sources = new[] { new { document = "local", sheet = "CSV", range = (string?)null } };
        string args = JsonSerializer.Serialize(new { sources, sql });
        var responses = new ScriptedHandler(Complete("a", Call("query", ToolNames.DATA_QUERY, args)),
            Complete("b", Message("Maple, 7")));
        using var session = new Session(responses);
        var file = Path.Combine(AppContext.BaseDirectory, "tables", "monthly-orders.csv");
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Find the longest monthly streak",
            "--file", file, "--no-web"]), default);

        var query = Assert.Single(result.Executions);
        Assert.Null(query.Error);
        Assert.Equal<string?>(["Maple", "7"], Assert.Single(query.QueryResult!.Rows));
    }

    [Fact]
    public async Task QueriesTwoArchivedWorksheetsAndDisplaysTheObservedWindowResultAsync()
    {
        var sources = new[]
        {
            new { document = "zip1", sheet = "Sales", range = (string?)null },
            new { document = "zip2", sheet = "CSV", range = (string?)null }
        };
        const string sql = """
            WITH monthly AS (
              SELECT Region, Month, SUM(CAST(Revenue AS INTEGER)) AS amount
              FROM t1 JOIN t2 USING (StoreId) GROUP BY Region, Month
            ), previous AS (
              SELECT *, LAG(amount) OVER w AS prior, LAG(Month) OVER w AS prior_month
              FROM monthly WINDOW w AS (PARTITION BY Region ORDER BY Month)
            )
            SELECT Region, prior - amount AS drop_usd FROM previous
            WHERE date(prior_month, '+1 month') = Month ORDER BY drop_usd DESC LIMIT 1
            """;
        string args = JsonSerializer.Serialize(new { sources, sql });
        var responses = new ScriptedHandler(
            Complete("a", Call("sales", ToolNames.ARCHIVE_OPEN, """{"path":"monthly-sales.xlsx"}"""),
                Call("regions", ToolNames.ARCHIVE_OPEN, """{"path":"store-regions.csv"}""")),
            Complete("b", Call("query", ToolNames.DATA_QUERY, args)), Complete("c", Message("Harbor, 380")));
        using var session = new Session(responses);
        var file = Path.Combine(AppContext.BaseDirectory, "archives", "regional-sales.zip");
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Find the largest regional drop",
            "--file", file, "--no-web"]), default);
        var query = result.Executions[^1];
        Assert.Null(query.Error);
        Assert.Equal<string?>(["Harbor", "380"], Assert.Single(query.QueryResult!.Rows));
        string trace = session.Output.ToString();
        Assert.Contains("Input t1", trace);
        Assert.Contains("monthly-sales.xlsx", trace);
        Assert.Contains("store-regions.csv", trace);
        Assert.Contains("LAG(amount)", trace);
        Assert.Contains("Harbor | 380", trace);
    }
}
