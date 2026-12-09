using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Maps a bounded two-table comparison between the Responses API and local worksheets.</summary>
internal static class TableComparisonFunction
{
    internal static object Definition(DocumentHandle[] handles)
    {
        var text = new { type = "string" };
        var source = new
        {
            type = "object",
            properties = new
            {
                document = new { type = "string", @enum = handles.Select(handle => handle.Value) },
                sheet = text,
                range = new { type = new[] { "string", "null" } },
                key_column = text,
                value_column = text
            },
            required = new[] { "document", "sheet", "range", "key_column", "value_column" },
            additionalProperties = false
        };
        return Toolbox.Function(ToolNames.TABLE_COMPARE,
            "Match unique text keys across two table ranges. Left is the baseline, right is the later value. " +
            "Use exact sheet and column names. A null range uses the whole sheet with headers in row 1. " +
            "Set percentage for 100 * (right - left) / left, otherwise get right - left. " +
            "Unmatched keys and undefined rates are excluded. Descending ranks largest signed changes first.",
            new
            {
                left = source, right = source, percentage = new { type = "boolean" },
                descending = new { type = "boolean" },
                limit = new { type = "integer", minimum = 1, maximum = TableComparison.MAX_RESULTS }
            }, ["left", "right", "percentage", "descending", "limit"]);
    }

    internal static ToolExecution Execute(FunctionCall call, JsonElement args, Attachment? local,
        DocumentCatalog? catalog)
    {
        var (left, leftSource) = ReadSource(args.GetProperty("left"), local, catalog);
        var (right, rightSource) = ReadSource(args.GetProperty("right"), local, catalog);
        var result = TableComparison.Rank(left, right, args.GetProperty("percentage").GetBoolean(),
            args.GetProperty("descending").GetBoolean(), args.GetProperty("limit").GetInt32());
        string output = TableFunctions.SerializeResult(new
        {
            left = leftSource, right = rightSource, metric = result.Percentage ? "percent_change" : "difference",
            matched = result.Matched, left_only = result.LeftOnly, right_only = result.RightOnly,
            undefined = result.Undefined, rows = result.Rows.Select(row => new
            {
                key = row.Key, before = row.Before, after = row.After, change = row.Change,
                left_cell = row.LeftCell, right_cell = row.RightCell
            })
        });
        return ToolExecution.FromComparison(call, output, $"{leftSource} → {rightSource}", result);
    }

    private static (ComparisonTable Table, string Source) ReadSource(JsonElement input, Attachment? local,
        DocumentCatalog? catalog)
    {
        var handle = DocumentHandle.Parse(input.Required("document"));
        var file = handle == DocumentHandle.Local ? local : catalog?.Resolve(handle).File;
        if (file is null || file.Sheets.IsEmpty)
        {
            throw new FormatException($"No spreadsheet is available for '{handle.Value}' in this turn.");
        }

        var sheet = TableFunctions.FindSheet(file, input.Required("sheet"));
        var range = CellRange.Resolve(input.GetProperty("range").GetString(), sheet.Rows, sheet.Columns);
        var table = new ComparisonTable(sheet, range, input.Required("key_column"), input.Required("value_column"));
        return (table, $"{handle.Value}/{sheet.Name}!{range}");
    }
}
