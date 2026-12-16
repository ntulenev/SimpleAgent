using System.Text;
using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using SimpleAgent.OpenAI;
using SimpleAgent.Tools;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Models")]
public sealed class TableTests
{
    [Fact]
    public async Task CsvProvidesQuotedValuesFilteredTotalsAndOptionalTextAsync()
    {
        var file = await LoadAsync("dispatch.csv");
        Assert.True(file.HasText);
        var sheet = Assert.Single(file.Sheets);
        Assert.Equal("Dock 1, main gate", sheet.At(2, 4));
        using var listing = JsonDocument.Parse(Call(file, ToolNames.TABLE_LIST, new { }).Output);
        Assert.Equal(["Region", "Status", "Units", "Note"], Headers(listing.RootElement[0]));
        var result = Call(file, ToolNames.TABLE_QUERY, new
        {
            sheet = "CSV",
            range = (string?)null,
            operation = "sum",
            group_by = (string?)null,
            value_column = "Units",
            filters = new[] { new { column = "Region", op = "eq", value = "North" },
                new { column = "Status", op = "eq", value = "Delivered" } }
        });
        Assert.Null(result.Error);
        using var output = JsonDocument.Parse(result.Output);
        Assert.Equal(23, output.RootElement.GetProperty("result").GetDecimal());
        Assert.Contains("3/6 rows matched", result.TableSummary);
    }

    [Fact]
    public async Task WorkbookListsSheetsReadsRectanglesAndGroupsDecimalsAsync()
    {
        var file = await LoadAsync("orders.xlsx");
        Assert.False(file.HasText);
        Assert.DoesNotContain(ToolNames.READ_FILE, new AgentTask("Inspect", false, file).Tools);
        Assert.Equal(["Orders", "Targets"], file.Sheets.Select(sheet => sheet.Name));
        var list = Call(file, ToolNames.TABLE_LIST, new { });
        using var listing = JsonDocument.Parse(list.Output);
        Assert.Equal(["ShipDate", "Region", "Status", "Units"], Headers(listing.RootElement[0]));
        Assert.Equal("Targets", listing.RootElement[1].GetProperty("sheet").GetString());
        var read = Call(file, ToolNames.TABLE_READ, new { sheet = "orders", range = "A1:B2" });
        Assert.Equal<string>(["ShipDate", "Region", "2026-01-01", "East"], read.Cells);
        Assert.DoesNotContain("2026-01-01 East", read.Cells);
        Assert.Equal("""[["ShipDate","Region"],["2026-01-01","East"]]""", read.Output);
        var groups = Call(file, ToolNames.TABLE_QUERY, new
        {
            sheet = "Orders",
            range = "A1:D7",
            operation = "sum",
            group_by = "Region",
            value_column = "Units",
            filters = new[] { new { column = "Status", op = "eq", value = "Shipped" } }
        });
        Assert.Null(groups.Error);
        using var output = JsonDocument.Parse(groups.Output);
        var totals = output.RootElement.GetProperty("result").EnumerateArray().ToDictionary(
            item => item.GetProperty("group").GetString()!, item => item.GetProperty("value").GetDecimal());
        Assert.Equal(22, totals["West"]);
        Assert.Equal(20, totals["East"]);
        Assert.Equal(12, totals["North"]);
        Assert.Contains("5/6 rows matched", groups.TableSummary);
    }

    [Theory]
    [InlineData("D1:A1")]
    [InlineData("B0")]
    [InlineData("B2:C99")]
    [InlineData("garbage")]
    public async Task InvalidRangesReturnRecoverableErrorsAsync(string range)
    {
        var file = await LoadAsync("orders.xlsx");
        Assert.NotNull(Call(file, ToolNames.TABLE_READ, new { sheet = "Orders", range }).Error);
    }

    [Theory]
    [InlineData("count", 2)]
    [InlineData("sum", 10)]
    [InlineData("min", 2)]
    [InlineData("max", 8)]
    [InlineData("average", 5)]
    public void QueryUsesHeaderRangeAndNumericComparisons(string operation, int expected)
    {
        var sheet = new TableSheet("Data", [["Title"], ["Units"], ["2"], ["8"], ["11"]]);
        var range = CellRange.Resolve("A2:A5", sheet.Rows, sheet.Columns);
        var (matched, values) = TableQuery.Execute(sheet, range, [new("Units", "lt", "10")], operation, "Units", null);
        Assert.Equal(2, matched);
        Assert.Equal(expected, values[string.Empty]);
    }

    [Theory]
    [InlineData("ne", "North", 1)]
    [InlineData("contains", "ort", 1)]
    [InlineData("le", "North", 1)]
    [InlineData("ge", "South", 1)]
    [InlineData("gt", "North", 1)]
    public void TextFiltersIgnoreCaseAndBlankRows(string operation, string value, int expected)
    {
        var sheet = new TableSheet("Data", [["Region"], ["NORTH"], [], ["south"]]);
        var range = CellRange.Resolve(null, sheet.Rows, sheet.Columns);
        var (matched, values) = TableQuery.Execute(sheet, range, [new("region", operation, value)],
            "count", null, null);
        Assert.Equal(expected, matched);
        Assert.Equal(expected, values[string.Empty]);
    }

    [Fact]
    public void InvalidAggregatesAndAmbiguousHeadersProduceExplicitErrors()
    {
        var sheet = new TableSheet("Data", [["Units", "Units"], ["1", "unknown"]]);
        var range = CellRange.Resolve(null, sheet.Rows, sheet.Columns);
        Assert.Throws<FormatException>(() => TableQuery.Execute(sheet, range, [], "sum", "Units", null));
        Assert.Throws<FormatException>(() => TableQuery.Execute(sheet, range, [], "total", "Units", null));
        Assert.Throws<FormatException>(() => TableQuery.ParseOperation("1"));
        Assert.Throws<FormatException>(() => TableQuery.ParseOperation("SUM"));
        Assert.Throws<ArgumentNullException>(() => TableQuery.Execute(sheet, range, [null!],
            TableAggregate.Count, null, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => TableQuery.Execute(sheet, range, [],
            (TableAggregate)99, "Units", null));
        Assert.Throws<FormatException>(() => new TableFilter("Units", "invalid", "0"));
        var numeric = new TableSheet("Data", [["Units"], ["unknown"]]);
        Assert.Throws<FormatException>(() => TableQuery.Execute(numeric, CellRange.Resolve("A1:A2", 2, 1),
            [], "sum", "Units", null));
    }

    [Fact]
    public void EmptyNumericSetsKeepAnUnknownAverageAndZeroSum()
    {
        var sheet = new TableSheet("Data", [["Region", "Units"], ["North", ""]]);
        var range = CellRange.Resolve(null, sheet.Rows, sheet.Columns);
        Assert.Null(TableQuery.Execute(sheet, range, [], "average", "Units", null).Values[string.Empty]);
        Assert.Equal(0, TableQuery.Execute(sheet, range, [], "sum", "Units", null).Values[string.Empty]);
        Assert.Throws<FormatException>(() => CellRange.Resolve(null, 0, 0));
        Assert.Equal("AA1:AB1", CellRange.Resolve("aa1:ab1", 1, 28).ToString());
    }

    [Fact]
    public async Task QuotedMultilineCsvAndLargeCsvRemainUsableAsTablesAsync()
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.csv");
        try
        {
            await File.WriteAllTextAsync(path, "Name,Note\nA,\"first\nsecond\"\nB," + new string('x', 34_000));
            var file = await AttachmentReader.LoadAsync(path, default);
            Assert.False(file.HasText);
            var sheet = Assert.Single(file.Sheets);
            Assert.Equal(3, sheet.Rows);
            Assert.Equal("first\nsecond", sheet.At(2, 2));
            Assert.NotNull(Call(file, ToolNames.TABLE_READ, new { sheet = "CSV", range = "B3" }).Error);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task RejectsOversizedBinaryAndInvalidUtf8BeforeModelUseAsync()
    {
        string basePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        string csv = basePath + ".csv";
        string xlsx = basePath + ".xlsx";
        try
        {
            await File.WriteAllBytesAsync(csv, [0xff]);
            await Assert.ThrowsAsync<DecoderFallbackException>(() => AttachmentReader.LoadAsync(csv, default));
            await File.WriteAllBytesAsync(csv, [0]);
            await Assert.ThrowsAsync<InvalidDataException>(() => AttachmentReader.LoadAsync(csv, default));
            using (var file = File.Create(csv))
            {
                file.SetLength(4 * 1024 * 1024 + 1);
            }

            await Assert.ThrowsAsync<InvalidDataException>(() => AttachmentReader.LoadAsync(csv, default));
            await File.WriteAllTextAsync(xlsx, "invalid workbook");
            await Assert.ThrowsAsync<InvalidDataException>(() => AttachmentReader.LoadAsync(xlsx, default));
        }
        finally
        {
            File.Delete(csv);
            File.Delete(xlsx);
        }
    }

    [Fact]
    public async Task UnknownSheetsOversizedRangesAndUnavailableTableToolsReportErrorsAsync()
    {
        var file = await LoadAsync("orders.xlsx");
        Assert.NotNull(Call(file, ToolNames.TABLE_READ, new { sheet = "Unknown", range = "A1" }).Error);
        var text = Attachment.FromUtf8("plain.txt", "some text"u8);
        Assert.NotNull(Call(text, ToolNames.TABLE_LIST, new { }).Error);
        var wide = new TableSheet("Wide", [Enumerable.Repeat("x", 201)]);
        var wideFile = Attachment.FromSheets("wide.xlsx", [wide]);
        Assert.NotNull(Call(wideFile, ToolNames.TABLE_READ, new { sheet = "Wide", range = "A1:GS1" }).Error);
    }

    [Theory]
    [InlineData(12, true)]
    [InlineData(16000, false)]
    public void ComparesTwoRectanglesInOneSheetWithinTheOutputLimit(int keyLength, bool succeeds)
    {
        string key = new('X', keyLength);
        var sheet = new TableSheet("Data", [["Plan", "Count", "Actual", "Total"], [key, "32", key, "48"]]);
        var file = Attachment.FromSheets("both.xlsx", [sheet]);
        var result = Call(file, ToolNames.TABLE_COMPARE, new
        {
            left = new
            {
                document = "local",
                sheet = "Data",
                range = "A1:B2",
                key_column = "Plan",
                value_column = "Count"
            },
            right = new
            {
                document = "local",
                sheet = "Data",
                range = "C1:D2",
                key_column = "Actual",
                value_column = "Total"
            },
            percentage = true,
            descending = true,
            limit = 1
        });
        if (succeeds)
        {
            Assert.Null(result.Error);
            Assert.Equal(new RankedChange(key, 32, 48, 50, "B2", "D2"), Assert.Single(result.Comparison!.Rows));
        }
        else
        {
            Assert.Contains("too large", result.Error);
            Assert.Null(result.Comparison);
        }
    }

    [Fact]
    public void ListPreservesFirstRowPositionsAndReportsEmptySheets()
    {
        var ragged = new TableSheet("Ragged", [["  Units  ", "", "Units", "Units"], ["a", "b", "c", "d", "e"]]);
        var file = Attachment.FromSheets("schema.xlsx", [ragged, new TableSheet("Empty", [])]);
        using var result = JsonDocument.Parse(Call(file, ToolNames.TABLE_LIST, new { }).Output);
        Assert.Equal(["  Units  ", "", "Units", "Units", ""], Headers(result.RootElement[0]));
        Assert.Equal(5, result.RootElement[0].GetProperty("columns").GetInt32());
        Assert.Empty(Headers(result.RootElement[1]));
        Assert.Equal("A1:E2", result.RootElement[0].GetProperty("range").GetString());
        Assert.Equal(JsonValueKind.Null, result.RootElement[1].GetProperty("range").ValueKind);
    }

    [Fact]
    public void ListBoundsWideAndEscapedHeadersAndKeepsLaterSheetsVisible()
    {
        var wide = new TableSheet("Wide", [Enumerable.Repeat("x", 201)]);
        var verbose = new TableSheet("Long", [["Order", new string('é', 3_000)]]);
        var large = new TableSheet("Large", [[new string('A', 20_000)]]);
        var normal = new TableSheet("Last", [["Amount"]]);
        var file = Attachment.FromSheets("large.xlsx", [wide, verbose, large, normal]);
        var list = Call(file, ToolNames.TABLE_LIST, new { });
        Assert.Null(list.Error);
        Assert.True(list.Output.Length <= 16_000);
        using var result = JsonDocument.Parse(list.Output);
        Assert.Equal(201, result.RootElement[0].GetProperty("columns").GetInt32());
        Assert.Equal(200, Headers(result.RootElement[0]).Length);
        Assert.Equal(["Order"], Headers(result.RootElement[1]));
        Assert.Empty(Headers(result.RootElement[2]));
        Assert.Equal(["Amount"], Headers(result.RootElement[3]));
    }

    [Fact]
    public void ListKeepsLegacyDimensionsWhenOnlyMetadataFits()
    {
        string name = new('N', 15_960);
        var file = Attachment.FromSheets("large.xlsx", [new TableSheet(name, [["Unit"]])]);
        using var result = JsonDocument.Parse(Call(file, ToolNames.TABLE_LIST, new { }).Output);
        var sheet = result.RootElement[0];
        Assert.Equal(name, sheet.GetProperty("sheet").GetString());
        Assert.Equal(1, sheet.GetProperty("rows").GetInt32());
        Assert.False(sheet.TryGetProperty("headers", out _));
    }

    [Fact]
    public void ListAndRangeErrorAgreeOnWideSheetBounds()
    {
        var rows = Enumerable.Range(1, 12).Select(row => Enumerable.Range(1, 27).Select(col => $"{row}-{col}"));
        var file = Attachment.FromSheets("wide.xlsx", [new TableSheet("Rack", rows)]);
        using var sheets = JsonDocument.Parse(Call(file, ToolNames.TABLE_LIST, new { }).Output);
        Assert.Equal("A1:AA12", sheets.RootElement[0].GetProperty("range").GetString());
        var invalid = Call(file, ToolNames.TABLE_READ, new { sheet = "Rack", range = "A1:AB13" });
        Assert.Equal("Requested A1:AB13. Available range: A1:AA12.", invalid.Error);
        var valid = Call(file, ToolNames.TABLE_READ, new { sheet = "Rack", range = "AA12" });
        Assert.Equal("""[["12-27"]]""", valid.Output);
        Assert.Contains("200 cells", Call(file, ToolNames.TABLE_READ, new { sheet = "Rack", range = "A1:AA12" }).Error);
        Assert.Contains("bottom-right: AA12", Call(file, ToolNames.TABLE_READ,
            new { sheet = "Rack", range = "A1:AA12" }).Error);
        Assert.Equal("A1:AAAA1", CellRange.Resolve("A1:AAAA1", 1, 18279).ToString());
        Assert.Throws<FormatException>(() => CellRange.Resolve("ZZZZZZZ1", 1, 1));
    }

    private static string[] Headers(JsonElement sheet) =>
        sheet.GetProperty("headers").EnumerateArray().Select(header =>
            Assert.IsType<string>(header.GetString())).ToArray();

    private static Task<Attachment> LoadAsync(string name) =>
        AttachmentReader.LoadAsync(Path.Combine(AppContext.BaseDirectory, "tables", name), default);

    private static ToolExecution Call(Attachment file, string name, object args) =>
        new Toolbox().Execute(new(new("test"), name, JsonSerializer.Serialize(args)), file);
}
