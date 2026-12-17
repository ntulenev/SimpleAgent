using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Exposes a bounded inner join with optional filtering and aggregation over all matching rows.</summary>
internal static class TableJoinFunction
{
    internal static ToolExecution Execute(FunctionCall call, JsonElement args, Attachment? local,
        DocumentCatalog? catalog)
    {
        var (left, leftLabel) = ReadSource(args.GetProperty(LEFT_KEY), local, catalog);
        var (right, rightLabel) = ReadSource(args.GetProperty(RIGHT_KEY), local, catalog);
        var join = new TableJoin(left, right);
        var sheet = join.Result;
        int matched = sheet.Rows - 1;
        string summary = $"{leftLabel} × {rightLabel} · {matched} matched · {join.LeftOnly} left only · " +
            $"{join.RightOnly} right only";
        TaskCheckpoint? checkpoint = null;
        object result;
        var query = args.GetProperty(QUERY_KEY);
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

        string output = TableFunctions.SerializeResult(new
        {
            result,
            matched,
            left_only = join.LeftOnly,
            right_only = join.RightOnly,
            left = leftLabel,
            right = rightLabel
        });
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
        string key = input.Required(JsonFields.KEY_COLUMN);
        var columns = input.GetProperty(COLUMNS_KEY).EnumerateArray().Select(column =>
            column.GetString() ?? throw new FormatException("Expected a column header."));
        return (new JoinSource(sheet, range, key, columns), $"{label} ({key})");
    }

    private const int PREVIEW_ROWS = 10;

    private const string COLUMNS_KEY = "columns";
    private const string LEFT_KEY = "left";
    private const string QUERY_KEY = "query";
    private const string RIGHT_KEY = "right";
}
