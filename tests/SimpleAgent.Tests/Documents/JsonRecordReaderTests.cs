using System.Text;
using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using SimpleAgent.OpenAI;
using SimpleAgent.Tools;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Documents")]
public sealed class JsonRecordReaderTests
{
    [Fact]
    public void ListsOnlyRecordArraysAndKeepsExactPathsFieldsAndScalarValues()
    {
        const string input = """
            {"unused":[1,2],"a/b":{"a~b":[{"id":"001","paid":true,"amount":1e+2,"note":null},
              {"id":"002","details":{"a":1},"tags":["x"]}]},"EMPTY":[],"Mixed":[4,{"id":3}]}
            """;
        var file = Decode(input);
        Assert.Equal(input, file.Content);
        var sheet = Assert.Single(file.Sheets);
        Assert.Equal("$/a~1b/a~0b", sheet.Name);
        Assert.Equal(3, sheet.Rows);
        Assert.Equal(6, sheet.Columns);
        Assert.Equal(["001", "true", "1e+2", "", "", ""], Row(sheet, 2));
        Assert.Equal(["002", "", "", "", "{\"a\":1}", "[\"x\"]"], Row(sheet, 3));
        var list = new Toolbox().Execute(new(new("test"), ToolNames.JSON_LIST, """{"document":"local"}"""), file);
        Assert.Null(list.Error);
        using var parsed = JsonDocument.Parse(list.Output);
        var entry = parsed.RootElement[0];
        Assert.Equal(2, entry.GetProperty("records").GetInt32());
        Assert.Equal(6, entry.GetProperty("field_count").GetInt32());
        Assert.Equal("tags", entry.GetProperty("fields")[5].GetString());
        Assert.DoesNotContain("001", list.Output);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[{}]")]
    [InlineData("[1,2,3]")]
    [InlineData("[{")]
    [InlineData("[{\"price\":1,\"price\":2}]")]
    [InlineData("[{\"Price\":1},{\"price\":2}]")]
    [InlineData("[{\" id\":3}]")]
    public void PreservesTheTextAndReturnsAnActionableListingError(string input)
    {
        var file = Decode(input);
        Assert.Empty(file.Sheets);
        var toolbox = new Toolbox();
        var list = toolbox.Execute(new(new("test"), ToolNames.JSON_LIST, "{}"), file);
        Assert.False(string.IsNullOrWhiteSpace(list.Error));
        var raw = toolbox.Execute(new(new("text"), ToolNames.READ_FILE, "{}"), file);
        Assert.Equal(input, raw.Output);
    }

    [Fact]
    public void ResolvesCaseSensitiveArrayPathsWithoutChangingSpreadsheetLookup()
    {
        var file = Decode("""{"A":[{"id":"upper"}],"a":[{"id":"lower"}]}""");
        Assert.Equal(2, file.Sheets.Length);
        var read = new Toolbox().Execute(new(new("test"), ToolNames.TABLE_READ,
            """{"sheet":"$/a","range":"A2","bottom_right":false}"""), file);
        Assert.Contains("lower", read.Output);
        var missing = new Toolbox().Execute(new(new("test2"), ToolNames.TABLE_READ,
            """{"sheet":"a","range":"A2","bottom_right":false}"""), file);
        Assert.Contains("json_list", missing.Error);
    }

    [Fact]
    public void EnforcesDepthArrayPathColumnAndCellLimits()
    {
        string manyArrays = JsonSerializer.Serialize(Enumerable.Range(0, 17)
            .ToDictionary(i => $"a{i}", _ => new[] { new { id = 1 } }));
        string deep = new string('[', 34) + "0" + new string(']', 34);
        string longPath = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            [new string('a', 130)] =
            new[] { new { id = 1 } }
        });
        var wide = Enumerable.Range(0, 65).ToDictionary(i => $"c{i}", i => i);
        var sparse = Enumerable.Range(0, 500).Select(i => new Dictionary<string, int> { [$"c{i % 50}"] = i });
        foreach (string input in new[] { manyArrays, deep, longPath, JsonSerializer.Serialize(new[] { wide }),
            JsonSerializer.Serialize(sparse) })
        {
            Assert.NotNull(Decode(input).Json!.Error);
        }
    }

    [Fact]
    public void BoundsTheListingWhenAFieldNameIsLongAndKeepsItsCount()
    {
        string input = JsonSerializer.Serialize(new[] { new Dictionary<string, int> { ["id"] = 1,
            [new string('x', 17_000)] = 2 } });
        var list = new Toolbox().Execute(new(new("list"), ToolNames.JSON_LIST, "{}"), Decode(input));
        using var result = JsonDocument.Parse(list.Output);
        Assert.Equal(2, result.RootElement[0].GetProperty("field_count").GetInt32());
        Assert.Equal(1, result.RootElement[0].GetProperty("fields").GetArrayLength());
    }

    [Fact]
    public void HandlesRootArraysAndCancellation()
    {
        var sheet = Assert.Single(Decode("""[{},{"x":false}]""").Sheets);
        Assert.Equal("$", sheet.Name);
        Assert.Equal("", sheet.At(2, 1));
        Assert.Equal("false", sheet.At(3, 1));
        var text = Attachment.FromUtf8("sample.json", "[]"u8);
        Assert.Throws<OperationCanceledException>(() => JsonRecordReader.Decode(text, new CancellationToken(true)));
    }

    private static string[] Row(TableSheet sheet, int row) =>
        Enumerable.Range(1, sheet.Columns).Select(i => sheet.At(row, i)).ToArray();

    private static Attachment Decode(string input) =>
        JsonRecordReader.Decode(Attachment.FromUtf8("input.json", Encoding.UTF8.GetBytes(input)), default);
}
