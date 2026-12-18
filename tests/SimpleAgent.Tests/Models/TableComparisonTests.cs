using SimpleAgent.Models.Tables;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Models")]
public sealed class TableComparisonTests
{
    [Fact]
    public void IndexKeepsSourceOrderAndCannotBeCleared()
    {
        var table = Source([["Id", "Units"], ["B", "1"], ["A", "1"]]);
        Assert.Equal(["B", "A"], table.Rows.Keys);
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, int>)table.Rows).Clear());
        Assert.Equal(2, TableComparison.Rank(table, table, false, false, 2).Matched);
    }

    [Fact]
    public void RanksSignedChangesByKeyAndReturnsBothPhysicalCells()
    {
        var before = Source([["Id", "Units"], ["D", "0"], ["B", "15"], ["A", "50"], ["Lost", "7"]]);
        var after = Source([["Id", "Units"], ["A", "45"], ["New", "8"], ["B", "10"], ["D", "2"]]);
        var difference = TableComparison.Rank(before, after, false, false, 2);
        Assert.Equal(3, difference.Matched);
        Assert.Equal(1, difference.LeftOnly);
        Assert.Equal(1, difference.RightOnly);
        Assert.Equal(0, difference.Undefined);
        Assert.Equal(new RankedChange("A", 50, 45, -5, "B4", "B2"), difference.Rows[0]);
        Assert.Equal(new RankedChange("B", 15, 10, -5, "B3", "B4"), difference.Rows[1]);
        var percent = TableComparison.Rank(before, after, true, true, 1);
        Assert.Equal(1, percent.Undefined);
        Assert.Equal(-10, Assert.Single(percent.Rows).Change);
        Assert.Throws<FormatException>(() => TableComparison.Rank(before, after, false, true, 0));
        Assert.Throws<FormatException>(() => TableComparison.Rank(before, after, false, true, 11));
    }

    [Fact]
    public void MatchesTrimmedOrdinalKeysAndRejectsAmbiguousOrMissingData()
    {
        var left = Source([["Id", "Units"], [" X ", "11"], [], ["x", "bad"]]);
        var right = Source([["Id", "Units"], ["X", "0"]]);
        Assert.Equal(-100, Assert.Single(TableComparison.Rank(left, right, true, false, 5).Rows).Change);
        var other = Source([["Id", "Units"], ["z", "2"]]);
        Assert.Empty(TableComparison.Rank(left, other, false, true, 2).Rows);
        Assert.Throws<FormatException>(() => TableComparison.Rank(left, left, false, true, 1));
        Assert.Throws<FormatException>(() => Source([["Id", "Units"], ["X", "1"], [" X ", "2"]]));
        Assert.Throws<FormatException>(() => Source([["Id", "Units"], ["", "2"]]));
        Assert.Throws<FormatException>(() => Source([["Id", "Units", "Units"], ["X", "1", "2"]]));
    }

    private static ComparisonTable Source(string[][] rows)
    {
        var sheet = new TableSheet("Sales", rows);
        return new ComparisonTable(sheet, CellRange.Resolve(null, sheet.Rows, sheet.Columns), "Id", "Units");
    }
}
