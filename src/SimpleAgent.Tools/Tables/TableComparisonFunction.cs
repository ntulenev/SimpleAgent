using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Maps a bounded two-table comparison between the Responses API and local worksheets.</summary>
internal static class TableComparisonFunction
{
    internal static ToolExecution Execute(FunctionCall call, JsonElement args, Attachment? local,
        DocumentCatalog? catalog)
    {
        var (left, leftSource) = ReadSource(args.GetProperty("left"), local, catalog);
        var (right, rightSource) = ReadSource(args.GetProperty("right"), local, catalog);
        var result = TableComparison.Rank(left, right, args.GetProperty("percentage").GetBoolean(),
            args.GetProperty("descending").GetBoolean(), args.GetProperty("limit").GetInt32());
        string output = TableFunctions.SerializeResult(new
        {
            left = leftSource,
            right = rightSource,
            metric = result.Percentage ? "percent_change" : "difference",
            matched = result.Matched,
            left_only = result.LeftOnly,
            right_only = result.RightOnly,
            undefined = result.Undefined,
            rows = result.Rows.Select(row => new
            {
                key = row.Key,
                before = row.Before,
                after = row.After,
                change = row.Change,
                left_cell = row.LeftCell,
                right_cell = row.RightCell
            })
        });
        return ToolExecution.FromComparison(call, output, $"{leftSource} → {rightSource}", result);
    }

    private static (ComparisonTable Table, string Source) ReadSource(JsonElement input, Attachment? local,
        DocumentCatalog? catalog)
    {
        var (sheet, range, source) = TableFunctions.ReadSource(input, local, catalog);
        var table = new ComparisonTable(sheet, range, input.Required("key_column"), input.Required("value_column"));
        return (table, source);
    }
}
