using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Exposes a bounded inner join with optional filtering and aggregation over all matching rows.</summary>
internal static class TableJoinFunction
{
    internal static object Definition(DocumentHandle[] handles)
    {
        var text = new { type = "string" };
        var optionalText = new { type = new[] { "string", "null" } };
        var source = new
        {
            type = "object",
            properties = new
            {
                document = new { type = "string", @enum = handles.Select(handle => handle.Value) },
                sheet = text, range = optionalText, key_column = text,
                columns = new { type = "array", items = text, maxItems = JoinSource.MAX_COLUMNS }
            },
            required = new[] { "document", "sheet", "range", "key_column", "columns" }, additionalProperties = false
        };
        var query = new
        {
            type = new[] { "object", "null" },
            properties = new
            {
                filters = new { type = "array", items = TableFunctions.FilterSchema },
                operation = new { type = "string", @enum = TableQuery.OperationNames },
                value_column = optionalText, group_by = optionalText
            },
            required = new[] { "filters", "operation", "value_column", "group_by" }, additionalProperties = false
        };
        return Toolbox.Function(ToolNames.TABLE_JOIN,
            "Inner join two ranges by a trimmed case-sensitive key. Put the unique lookup on the right. " +
            "Select columns from each source using original headers. A null range uses the whole sheet. " +
            "In query use key, left.Header or right.Header for projected columns. Filter and aggregate all matches " +
            "as with table_query. A null query previews the first ten matched rows.",
            new { left = source, right = source, query }, ["left", "right", "query"]);
    }

    internal static ToolExecution Execute(FunctionCall call, JsonElement args, Attachment? local,
        DocumentCatalog? catalog)
    {
        var (left, leftLabel) = ReadSource(args.GetProperty("left"), local, catalog);
        var (right, rightLabel) = ReadSource(args.GetProperty("right"), local, catalog);
        var join = new TableJoin(left, right);
        var sheet = join.Result;
        int matched = sheet.Rows - 1;
        string summary = $"{leftLabel} × {rightLabel} · {matched} matched · {join.LeftOnly} left only · " +
            $"{join.RightOnly} right only";
        TaskCheckpoint? checkpoint = null;
        object result;
        var query = args.GetProperty("query");
        if (query.ValueKind == JsonValueKind.Null)
        {
            result = Preview(sheet);
        }
        else
        {
            var range = CellRange.Resolve(null, sheet.Rows, sheet.Columns);
            var (filtered, data, aggregate, check) = TableFunctions.Aggregate(query, sheet, range,
                $"{leftLabel} × {rightLabel}");
            checkpoint = check;
            result = new { filtered, aggregate, values = data };
            summary += $" · {filtered} after filters";
        }

        string output = TableFunctions.SerializeResult(new { result, matched, left_only = join.LeftOnly,
            right_only = join.RightOnly, left = leftLabel, right = rightLabel });
        var execution = ToolExecution.FromTable(call, output, summary);
        return checkpoint is null ? execution : execution.WithCheckpoint(checkpoint);
    }

    private static object Preview(TableSheet sheet)
    {
        int count = Math.Min(sheet.Rows, PREVIEW_ROWS + 1);
        var cells = Enumerable.Range(1, count).Select(row =>
            Enumerable.Range(1, sheet.Columns).Select(column => sheet.At(row, column)).ToArray()).ToArray();
        if (cells.Sum(row => row.Sum(cell => (long)cell.Length)) > TableFunctions.MAX_RESULT_CHARACTERS)
        {
            throw new FormatException("Join preview is too large. Select fewer columns or request an aggregate.");
        }

        return new { headers = cells[0], rows = cells.Skip(1), truncated = count < sheet.Rows };
    }

    private static (JoinSource Table, string Label) ReadSource(JsonElement input, Attachment? local,
        DocumentCatalog? catalog)
    {
        var (sheet, range, label) = TableFunctions.ReadSource(input, local, catalog);
        string key = input.Required("key_column");
        var columns = input.GetProperty("columns").EnumerateArray().Select(column =>
            column.GetString() ?? throw new FormatException("Expected a column header."));
        return (new JoinSource(sheet, range, key, columns), $"{label} ({key})");
    }

    private const int PREVIEW_ROWS = 10;
}
