using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using SimpleAgent.OpenAI;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Models")]
public sealed class TableJoinTests
{
    [Fact]
    public void RepeatedLeftKeysMatchOneRightRowInPhysicalOrder()
    {
        var left = Source([["Id", "Value"], [" 01 ", "a"], ["01", "b"], [], ["1", "c"], ["x", "d"]]);
        var right = Source([["Id", "Value"], ["01", "lookup"], ["X", "other"]]);
        var join = new TableJoin(left, right);
        Assert.Equal(2, join.LeftOnly);
        Assert.Equal(1, join.RightOnly);
        Assert.Equal(3, join.Result.Rows);
        Assert.Equal(["key", "left.Value", "right.Value"],
            Enumerable.Range(1, 3).Select(column => join.Result.At(1, column)));
        Assert.Equal("01", join.Result.At(2, 1));
        Assert.Equal("a", join.Result.At(2, 2));
        Assert.Equal("b", join.Result.At(3, 2));
        Assert.Equal("lookup", join.Result.At(3, 3));
    }

    [Fact]
    public void RejectsDuplicateLookupKeysAndMissingKeysInNonemptyRows()
    {
        var records = Source([["Id", "Value"], ["A", "1"]]);
        var duplicate = Source([["Id", "Value"], [" A", "1"], ["A", "2"]]);
        var missing = Source([["Id", "Value"], ["", "amount"]]);
        Assert.Contains("Duplicate key", Assert.Throws<FormatException>(() =>
            new TableJoin(records, duplicate)).Message);
        Assert.Contains("Missing key", Assert.Throws<FormatException>(() => new TableJoin(missing, records)).Message);
    }

    [Fact]
    public void LimitsProjectedColumnsAndIntermediateCells()
    {
        var sheet = new TableSheet("Data", [["Id", "Value"]]);
        var range = CellRange.Resolve(null, sheet.Rows, sheet.Columns);
        Assert.Throws<FormatException>(() => new JoinSource(sheet, range, " ", []));
        Assert.Throws<FormatException>(() => new JoinSource(sheet, range, "Id", ["Value", "value"]));
        Assert.Throws<FormatException>(() => new JoinSource(sheet, range, "Id", ["Unknown"]));
        Assert.Throws<FormatException>(() => new JoinSource(sheet, range, "Id", Enumerable.Repeat("Value", 9)));
        var many = new TableSheet("Many", Enumerable.Repeat(new[] { "A", "1" }, 17_000)
            .Prepend(["Id", "Value"]));
        var left = new JoinSource(many, CellRange.Resolve(null, many.Rows, many.Columns), "Id", ["Value"]);
        var right = Source([["Id", "Value"], ["A", "1"]]);
        Assert.Contains("50,000 cells", Assert.Throws<FormatException>(() => new TableJoin(left, right)).Message);
    }

    [Fact]
    public void ReturnsBoundedPreviewAndAggregatesBeyondItsLastRow()
    {
        var left = new TableSheet("Left", Enumerable.Repeat(new[] { "A", "2" }, 12).Prepend(["Id", "Amount"]));
        var right = new TableSheet("Right", [["Code", "Carrier"], ["A", "Kestrel"]]);
        var file = Attachment.FromSheets("source.xlsx", [left, right]);
        var records = new
        {
            document = "local",
            sheet = "Left",
            range = (string?)null,
            key_column = "Id",
            columns = new[] { "Amount" }
        };
        var lookup = new
        {
            document = "local",
            sheet = "Right",
            range = "A1:B2",
            key_column = "Code",
            columns = new[] { "Carrier" }
        };
        JsonElement Run(object? query)
        {
            string args = JsonSerializer.Serialize(new { left = records, right = lookup, query });
            var call = new Toolbox().Execute(new(new("test"), ToolNames.TABLE_JOIN, args), file);
            Assert.Null(call.Error);
            using var json = JsonDocument.Parse(call.Output);
            return json.RootElement.GetProperty("result").Clone();
        }

        var preview = Run(null);
        Assert.Equal(10, preview.GetProperty("rows").GetArrayLength());
        Assert.True(preview.GetProperty("truncated").GetBoolean());
        var total = Run(new
        {
            filters = Array.Empty<object>(),
            operation = "sum",
            value_column = "left.Amount",
            group_by = "right.Carrier"
        });
        Assert.Equal(24, total.GetProperty("values")[0].GetProperty("value").GetDecimal());
    }

    [Fact]
    public void EmptyJoinStillHasQueryableHeaders()
    {
        var join = new TableJoin(Source([["Id", "Value"], ["a", ""]]), Source([["Id", "Value"], ["b", ""]]));
        Assert.Equal(1, join.Result.Rows);
        var range = CellRange.Resolve(null, join.Result.Rows, join.Result.Columns);
        var (matched, values) = TableQuery.Execute(join.Result, range, [], TableAggregate.Count, null, null);
        Assert.Equal(0, matched);
        Assert.Equal(0, values[string.Empty]);
    }

    [Fact]
    public void OversizedJoinPreviewReturnsARecoverableError()
    {
        var file = Attachment.FromSheets("source.xlsx",
            [new TableSheet("Source", [["Id", "Memo"], ["A", new string('x', 17_000)]])]);
        var side = new
        {
            document = "local",
            sheet = "Source",
            range = (string?)null,
            key_column = "Id",
            columns = new[] { "Memo" }
        };
        string args = JsonSerializer.Serialize(new { left = side, right = side, query = (object?)null });
        var call = new Toolbox().Execute(new(new("test"), ToolNames.TABLE_JOIN, args), file);
        Assert.Contains("preview is too large", call.Error);
    }

    private static JoinSource Source(string[][] rows)
    {
        var sheet = new TableSheet("Data", rows);
        return new JoinSource(sheet, CellRange.Resolve(null, sheet.Rows, sheet.Columns), "Id", ["Value"]);
    }
}
