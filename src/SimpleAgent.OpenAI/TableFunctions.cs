using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Maps the three table tool contracts to bounded workbook operations.</summary>
internal static class TableFunctions
{
    internal static object Definition(string name, DocumentHandle[]? handles = null) => name switch
    {
        ToolNames.TABLE_LIST => Toolbox.Function(name,
            "List worksheet names and dimensions. CSV files have a single sheet named CSV.", new { }, [], handles),
        ToolNames.TABLE_READ => Toolbox.Function(name, "Read an A1 rectangle of up to 200 cells, including headers.",
            new { sheet = _text, range = _text }, ["sheet", "range"], handles),
        ToolNames.TABLE_QUERY => Toolbox.Function(name,
            "Aggregate a header-based rectangle. Null range selects the whole sheet. Use exact column headers. " +
            "Filters combine with AND. Use null group_by for one total and null value_column for count.",
            new
            {
                sheet = _text, range = _optionalText,
                filters = new { type = "array", items = _filterSchema },
                operation = new { type = "string", @enum = TableQuery.OperationNames },
                value_column = _optionalText, group_by = _optionalText
            }, ["sheet", "range", "filters", "operation", "value_column", "group_by"], handles),
        _ => throw new InvalidOperationException("Unknown table function.")
    };

    internal static ToolExecution Execute(FunctionCall call, JsonElement args, Attachment file)
    {
        if (call.Name == ToolNames.TABLE_LIST)
        {
            var sheets = file.Sheets.Select(s => new { sheet = s.Name, rows = s.Rows, columns = s.Columns });
            return Result(call, sheets, $"{file.Name} · {file.Sheets.Length} sheet(s)");
        }

        var sheet = FindSheet(file, args.Required("sheet"));
        var reference = args.GetProperty("range").GetString();
        var range = CellRange.Resolve(reference, sheet.Rows, sheet.Columns);
        if (call.Name == ToolNames.TABLE_READ)
        {
            int rows = range.Bottom - range.Top + 1;
            int columns = range.Right - range.Left + 1;
            if ((long)rows * columns > MAX_READ_CELLS)
            {
                throw new FormatException("Select a smaller range of at most 200 cells.");
            }

            if (args.TryGetProperty("document", out _))
            {
                var cells = new Dictionary<string, string>();
                for (int row = range.Top; row <= range.Bottom; row++)
                {
                    for (int column = range.Left; column <= range.Right; column++)
                    {
                        cells[CellRange.Address(row, column)] = sheet.At(row, column);
                    }
                }

                return Result(call, cells, $"{sheet.Name} · {range} · {cells.Count} cell(s)");
            }

            var values = Enumerable.Range(range.Top, rows).Select(row =>
                Enumerable.Range(range.Left, columns).Select(column => sheet.At(row, column)));
            return Result(call, values, $"{sheet.Name} · {range} · {rows} rows × {columns} columns");
        }

        var filters = args.GetProperty("filters").EnumerateArray().Select(f =>
            new TableFilter(f.Required("column"), f.Required("op"), f.Required("value"))).ToArray();
        string operationName = args.Required("operation");
        var operation = TableQuery.ParseOperation(operationName);
        string? value = args.GetProperty("value_column").GetString();
        string? group = args.GetProperty("group_by").GetString();
        var (matched, valuesByGroup) = TableQuery.Execute(sheet, range, filters, operation, value, group);
        int scanned = range.Bottom - range.Top;
        object? data = group is null ? valuesByGroup[string.Empty] :
            valuesByGroup.Select(g => new { group = g.Key, value = g.Value });
        return Result(call, new { matched, scanned, result = data },
            $"{sheet.Name} · {range} · {matched}/{scanned} rows matched · {operationName} {value}".TrimEnd());
    }

    private static ToolExecution Result(FunctionCall call, object value, string summary)
        => ToolExecution.FromTable(call, SerializeResult(value), summary);

    internal static TableSheet FindSheet(Attachment file, string name) =>
        file.Sheets.FirstOrDefault(sheet => sheet.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new FormatException($"Unknown worksheet '{name}'. Use table_list.");

    internal static string SerializeResult(object value)
    {
        string json = JsonSerializer.Serialize(value);
        if (json.Length > MAX_RESULT_CHARACTERS)
        {
            throw new FormatException("Table output is too large. Narrow the range or grouping.");
        }

        return json;
    }

    private const int MAX_READ_CELLS = 200;
    private const int MAX_RESULT_CHARACTERS = 16_000;
    private static readonly object _text = new { type = "string" };
    private static readonly object _optionalText = new { type = new[] { "string", "null" } };
    private static readonly object _filterSchema = new
    {
        type = "object",
        properties = new
        {
            column = _text,
            op = new { type = "string", @enum = TableFilter.OperatorNames },
            value = _text
        },
        required = new[] { "column", "op", "value" }, additionalProperties = false
    };
}
