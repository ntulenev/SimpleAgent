using SimpleAgent.Models.Tables;
using SimpleAgent.Tools;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Tools")]
public sealed class WorksheetQueryTests(ReaderFixture readers) : IClassFixture<ReaderFixture>
{
    [Fact]
    public void ReadsASelectedRangePreservingTextIdentifiersAndNulls()
    {
        var sheet = new TableSheet("IDs", [["skip"], ["x", "Quoted \"ID\"", "Amount"],
            ["x", "0002", "30"], ["x", "0001", "4"], ["x", "München"]]);
        var range = CellRange.Resolve("B2:C5", sheet.Rows, sheet.Columns);
        var source = new QuerySource(sheet, range, "IDs!B2:C5");
        var query = new WorksheetQuery(""""
            SELECT "Quoted ""ID""", Amount FROM t1 ORDER BY CAST(Amount AS INTEGER)
            """", [source]);
        var result = readers.Worksheets.Execute(query, default);

        Assert.Equal(["Quoted \"ID\"", "Amount"], result.Columns.ToArray());
        Assert.Equal<string?>(["München", null], result.Rows[0]);
        Assert.Equal<string?>(["0001", "4"], result.Rows[1]);
        Assert.Equal<string?>(["0002", "30"], result.Rows[2]);
        Assert.False(result.Truncated);
    }

    [Theory]
    [InlineData("DELETE FROM t1")]
    [InlineData("CREATE TABLE extra(a)")]
    [InlineData("ATTACH ':memory:' AS extra")]
    [InlineData("PRAGMA database_list")]
    [InlineData("SELECT name FROM sqlite_schema")]
    [InlineData("SELECT 'first'; SELECT 'second'")]
    [InlineData("SELECT ?")]
    [InlineData("SELECT randomblob(10)")]
    [InlineData("SELECT * FROM t2")]
    [InlineData("EXPLAIN SELECT * FROM t1")]
    [InlineData("SELECT CAST(Value AS BLOB) FROM t1")]
    [InlineData("SELECT \"Misspelled Header\" FROM t1")]
    [InlineData("-- empty")]
    public void RejectsUnsupportedStatements(string sql)
    {
        var query = new WorksheetQuery(sql, [Source("Value", 1)]);
        Assert.Throws<FormatException>(() => readers.Worksheets.Execute(query, default));
    }

    [Fact]
    public void ReadsEmptyResultsAndHeaderOnlySources()
    {
        var query = new WorksheetQuery("SELECT Value FROM t1; -- keep column names", [Source("Value", 0)]);
        var result = readers.Worksheets.Execute(query, default);
        Assert.Empty(result.Rows);
        Assert.Equal("Value", Assert.Single(result.Columns));
        Assert.False(result.Truncated);
    }

    [Fact]
    public void LimitsRowsAndDistinguishesExactlyFullResultsFromTruncatedOnes()
    {
        var engine = readers.Worksheets;
        var result = engine.Execute(new WorksheetQuery("SELECT * FROM t1", [Source("Value", 26)]), default);
        Assert.True(result.Truncated);
        Assert.Equal(25, result.Rows.Length);
        Assert.False(engine.Execute(new WorksheetQuery("SELECT * FROM t1", [Source("Value", 25)]), default).Truncated);
    }

    [Fact]
    public void CancelsAndBoundsQueryWork()
    {
        var source = Source("Value", 250);
        var query = new WorksheetQuery("SELECT COUNT(*) FROM t1 a, t1 b, t1 c", [source]);
        var engine = readers.Worksheets;
        Assert.Throws<OperationCanceledException>(() => engine.Execute(query, new CancellationToken(true)));
        Assert.Contains("budget", Assert.Throws<FormatException>(() => engine.Execute(query, default)).Message);
    }

    [Fact]
    public void ValidatesSourcesHeadersAndStatementSize()
    {
        var source = Source("Value", 1);
        Assert.Throws<FormatException>(() => new WorksheetQuery("SELECT 1", []));
        Assert.Throws<FormatException>(() => new WorksheetQuery("SELECT 1", Enumerable.Repeat(source, 4)));
        Assert.Throws<FormatException>(() => new WorksheetQuery("SELECT \0", [source]));
        Assert.Throws<FormatException>(() => new WorksheetQuery(new string('x', 4097), [source]));
        Assert.Throws<FormatException>(() => new WorksheetQuery("SELECT 1", [Source("Value", 20_000)]));
        var sheet = new TableSheet("sheet", [["id", "ID"]]);
        var duplicate = new QuerySource(sheet, CellRange.Resolve(null, 1, 2), "sheet");
        var query = new WorksheetQuery("SELECT 1", [duplicate]);
        Assert.Throws<FormatException>(() => readers.Worksheets.Execute(query, default));
    }

    private static QuerySource Source(string header, int rows)
    {
        var sheet = new TableSheet("CSV", Enumerable.Repeat(new[] { "x" }, rows).Prepend([header]));
        return new QuerySource(sheet, CellRange.Resolve(null, sheet.Rows, sheet.Columns), "CSV");
    }
}
