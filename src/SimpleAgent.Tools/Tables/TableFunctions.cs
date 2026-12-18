using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Maps the three table tool contracts to bounded workbook operations.</summary>
internal static class TableFunctions
{
    internal static ToolExecution Execute(FunctionCall call, JsonElement args, Attachment file)
    {
        if (call.Name == ToolNames.TABLE_LIST)
        {
            return ListSheets(call, file);
        }

        var sheet = FindSheet(file, args.Required(JsonFields.SHEET));
        var reference = args.GetProperty(RANGE_KEY).GetString();
        string? document = args.TryGetProperty(DOCUMENT_KEY, out var handle) ? handle.GetString() : null;
        string source = $"{(document is null or "local" ? file.Name : document)}/{sheet.Name}";
        if (call.Name == ToolNames.TABLE_READ)
        {
            bool verifyCorner = args.TryGetProperty(BOTTOM_RIGHT_KEY, out var target) && target.GetBoolean();
            try
            {
                var cells = CellRange.Resolve(reference, sheet.Rows, sheet.Columns);
                return ReadCells(call, sheet, cells, source, document is not null, verifyCorner);
            }
            catch (FormatException ex) when (verifyCorner && sheet.Rows > 0 && sheet.Columns > 0)
            {
                return ToolExecution.Failed(call, ex.Message).WithCheckpoint(TaskCheckpoint.ForLastCell(source,
                    sheet, null));
            }
        }

        var range = CellRange.Resolve(reference, sheet.Rows, sheet.Columns);
        var (matched, data, aggregate, checkpoint) = Aggregate(args, sheet, range, $"{source}!{range}");
        int scanned = range.Bottom - range.Top;
        return Result(call, new { matched, scanned, result = data },
            $"{sheet.Name} · {range} · {matched}/{scanned} rows matched · {aggregate}", checkpoint);
    }

    private static ToolExecution ReadCells(FunctionCall call, TableSheet sheet, CellRange range, string source,
        bool addressCells, bool verifyCorner)
    {
        int rows = range.Bottom - range.Top + 1;
        int columns = range.Right - range.Left + 1;
        if ((long)rows * columns > MAX_READ_CELLS)
        {
            string lastCell = CellRange.Address(sheet.Rows, sheet.Columns);
            throw new FormatException($"Requested {range} ({(long)rows * columns} cells). Read at most " +
                $"{MAX_READ_CELLS} cells. Sheet bounds: A1:{lastCell}. For a corner value, read just its " +
                $"address (bottom-right: {lastCell}).");
        }

        var corner = verifyCorner || (rows == 1 && columns == 1 && range.Bottom == sheet.Rows
            && range.Right == sheet.Columns) ? TaskCheckpoint.ForLastCell(source, sheet, range) : null;
        if (addressCells)
        {
            var cells = new Dictionary<string, string>();
            for (int row = range.Top; row <= range.Bottom; row++)
            {
                for (int column = range.Left; column <= range.Right; column++)
                {
                    cells[CellRange.Address(row, column)] = sheet.At(row, column);
                }
            }

            return Result(call, cells, $"{sheet.Name} · {range} · {cells.Count} cell(s)", corner)
                .WithAddressedCells(cells);
        }

        var values = Enumerable.Range(range.Top, rows).Select(row =>
            Enumerable.Range(range.Left, columns).Select(column => sheet.At(row, column)));
        return Result(call, values, $"{sheet.Name} · {range} · {rows} rows × {columns} columns", corner,
            values.SelectMany(row => row));
    }

    internal static (int Matched, object? Data, string Aggregate, TaskCheckpoint? Checkpoint) Aggregate(
        JsonElement args, TableSheet sheet, CellRange range, string source)
    {
        var filters = args.GetProperty(FILTERS_KEY).EnumerateArray().Select(f =>
            new TableFilter(f.Required(JsonFields.COLUMN), f.Required(JsonFields.OP),
                    f.Required(JsonFields.VALUE))).ToArray();
        string operationName = args.Required(JsonFields.OPERATION);
        var operation = TableQuery.ParseOperation(operationName);
        string? value = args.GetProperty(VALUE_COLUMN_KEY).GetString();
        string? group = args.GetProperty(GROUP_BY_KEY).GetString();
        var (matched, valuesByGroup) = TableQuery.Execute(sheet, range, filters, operation, value, group);
        object? data = group is null ? valuesByGroup[string.Empty] :
            valuesByGroup.Select(g => new { group = g.Key, value = g.Value });
        string aggregate = $"{operationName} {value}".TrimEnd();
        var checkpoint = group is null ? null : TaskCheckpoint.ForGroups(source,
            $"Highest {aggregate} by {group}" + string.Concat(args.GetProperty(FILTERS_KEY).EnumerateArray().Select(f =>
                $" · {f.Required(JsonFields.COLUMN)} {f.Required(JsonFields.OP)} {f.Required(JsonFields.VALUE)}")),
            valuesByGroup);
        return (matched, data, aggregate, checkpoint);
    }

    private static ToolExecution ListSheets(FunctionCall call, Attachment file)
    {
        var listing = file.Sheets.Select(s => new
        {
            sheet = s.Name,
            rows = s.Rows,
            columns = s.Columns,
            range = s.Rows == 0 || s.Columns == 0 ? null : CellRange.Resolve(null, s.Rows, s.Columns).ToString(),
            headers = new List<string>()
        }).ToArray();
        string summary = $"{file.Name} · {listing.Length} sheet(s)";
        int remaining = MAX_RESULT_CHARACTERS - JsonSerializer.Serialize(listing).Length;
        if (remaining < 0)
        {
            var bounds = listing.Select(s => new { s.sheet, s.rows, s.columns, s.range }).ToArray();
            return JsonSerializer.Serialize(bounds).Length <= MAX_RESULT_CHARACTERS ? Result(call, bounds, summary) :
                Result(call, listing.Select(s => new { s.sheet, s.rows, s.columns }), summary);
        }

        for (int index = 0; index < listing.Length; index++)
        {
            int budget = remaining / (listing.Length - index);
            remaining -= AppendHeaders(file.Sheets[index], listing[index].headers, budget);
        }

        return Result(call, listing, summary);
    }

    internal static ToolExecution ListArrays(FunctionCall call, JsonRecordIndex index)
    {
        if (index.Error is not null)
        {
            return ToolExecution.Failed(call, index.Error);
        }

        var listing = index.Arrays.Select(sheet => new
        {
            path = sheet.Name,
            records = sheet.Rows - 1,
            field_count = sheet.Columns,
            fields = new List<string>()
        }).ToArray();
        int remaining = MAX_RESULT_CHARACTERS - JsonSerializer.Serialize(listing).Length;
        for (int i = 0; i < listing.Length; i++)
        {
            remaining -= AppendHeaders(index.Arrays[i], listing[i].fields, remaining / (listing.Length - i));
        }

        return ToolExecution.FromJsonList(call, SerializeResult(listing), index);
    }

    private static int AppendHeaders(TableSheet sheet, ICollection<string> headers, int budget)
    {
        int used = 0;
        for (int column = 1; column <= Math.Min(sheet.Columns, MAX_READ_CELLS); column++)
        {
            string value = sheet.At(1, column);
            if (value.Length > budget - used)
            {
                break;
            }

            int encoded = JsonSerializer.Serialize(value).Length + (headers.Count == 0 ? 0 : 1);
            if (encoded > budget - used)
            {
                break;
            }

            headers.Add(value);
            used += encoded;
        }

        return used;
    }

    private static ToolExecution Result(FunctionCall call, object value, string summary, TaskCheckpoint? check = null,
        IEnumerable<string>? cells = null)
    {
        var result = ToolExecution.FromTable(call, SerializeResult(value), summary);
        if (cells is not null)
        {
            result = result.WithCells(cells);
        }
        return check is null ? result : result.WithCheckpoint(check);
    }

    internal static (TableSheet Sheet, CellRange Range, string Source) ReadSource(JsonElement input,
        Attachment? local, DocumentCatalog? catalog, bool includeFileName = false)
    {
        var handle = DocumentHandle.Parse(input.Required(DOCUMENT_KEY));
        var file = handle == DocumentHandle.Local ? local : catalog?.ResolveFile(handle);
        if (file is null || file.Sheets.IsEmpty)
        {
            throw new FormatException($"No spreadsheet is available for '{handle.Value}' in this turn.");
        }

        var sheet = FindSheet(file, input.Required(JsonFields.SHEET));
        var range = CellRange.Resolve(input.GetProperty(RANGE_KEY).GetString(), sheet.Rows, sheet.Columns);
        string origin = includeFileName ? $"{handle.Value}/{file.Name}" : handle.Value;
        string source = $"{origin}/{sheet.Name}!{range}";
        if (includeFileName && file.Json is not null)
        {
            int records = range.Bottom - range.Top;
            source += $" · {records} JSON {(records == 1 ? "record" : "records")}";
        }

        return (sheet, range, source);
    }

    internal static TableSheet FindSheet(Attachment file, string name) =>
        file.Sheets.FirstOrDefault(sheet => sheet.Name.Equals(name,
            file.Json is null ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        ?? throw new FormatException(file.Json is null ? $"Unknown worksheet '{name}'. Use table_list." :
            $"Unknown JSON array '{name}'. Use the exact path returned by json_list.");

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
    internal const int MAX_RESULT_CHARACTERS = 16_000;

    private const string BOTTOM_RIGHT_KEY = "bottom_right";
    private const string DOCUMENT_KEY = "document";
    private const string FILTERS_KEY = "filters";
    private const string GROUP_BY_KEY = "group_by";
    private const string RANGE_KEY = "range";
    private const string VALUE_COLUMN_KEY = "value_column";
}
