using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Tools;
using SimpleAgent.Tools;
using Xunit;
using static SimpleAgent.Tests.DocumentResponses;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Tools")]
public sealed class TableComparisonRunTests(ReaderFixture readers) : IClassFixture<ReaderFixture>
{
    [Fact]
    public async Task ComparesLocalWorkbookAndRemoteCsvOnlyAfterHandleIsAdvertisedAsync()
    {
        using var reader = new WebDocumentReader(readers.Downloads, new DocumentHandler(_ =>
            Body("Zone,Count\nMoor,200\nRidge,424"u8.ToArray(), "text/csv")));
        var left = new
        {
            document = "local",
            sheet = "FY2023",
            range = "A1:B9",
            key_column = "Region",
            value_column = "Units"
        };
        var right = new
        {
            document = "web1",
            sheet = "CSV",
            range = (string?)null,
            key_column = "Zone",
            value_column = "Count"
        };
        string args = JsonSerializer.Serialize(new { left, right, percentage = false, descending = true, limit = 1 });
        var responses = new ScriptedHandler(Complete("a", Call("open", ToolNames.OPEN_DOCUMENT,
            """{"url":"https://example.org/new.csv"}"""), Call("early", ToolNames.TABLE_COMPARE, args)),
            Complete("b", Call("compare", ToolNames.TABLE_COMPARE, args)), Complete("c", Message("Ridge")));
        using var session = new Session(responses, documents: reader);
        var file = Path.Combine(AppContext.BaseDirectory, "tables", "regional-units.xlsx");
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Compare reports", "--file", file]),
            default);

        Assert.NotNull(result.Executions[1].Error);
        var execution = result.Executions[2];
        Assert.Null(execution.Error);
        var ranked = Assert.Single(execution.Comparison!.Rows);
        Assert.Equal(59, ranked.Change);
        Assert.Equal("Ridge", ranked.Key);
        using var json = JsonDocument.Parse(execution.Output);
        Assert.Equal("B3", json.RootElement.GetProperty("rows")[0].GetProperty("right_cell").GetString());
        var schema = responses.Requests[1].GetProperty("tools").EnumerateArray()
            .Single(tool => tool.GetProperty("name").GetString() == ToolNames.TABLE_COMPARE);
        foreach (string side in new[] { "left", "right" })
        {
            var input = schema.GetProperty("parameters").GetProperty("properties").GetProperty(side);
            Assert.False(input.GetProperty("additionalProperties").GetBoolean());
            Assert.Equal(["local", "web1"], input.GetProperty("properties").GetProperty("document")
                .GetProperty("enum").EnumerateArray().Select(value => value.GetString()));
        }

        string trace = session.Output.ToString();
        Assert.Contains("local/FY2023!A1:B9", trace);
        Assert.Contains("web1/CSV!A1:B3", trace);
        Assert.Contains("2 matched", trace);
        Assert.Contains("B4 = 365", trace);
        Assert.Contains("B3 = 424", trace);
    }
}
