namespace SimpleAgent.Models.Tables;

/// <summary>Indexes a header-based table by its unique text keys, preserving physical cell addresses.</summary>
public sealed class ComparisonTable
{
    /// <summary>Selects the key and numeric columns used in a comparison.</summary>
    /// <param name="sheet">The source worksheet snapshot.</param>
    /// <param name="range">The table rectangle including its header row.</param>
    /// <param name="keyColumn">The unique row identifier column.</param>
    /// <param name="valueColumn">The measure to compare.</param>
    public ComparisonTable(TableSheet sheet, CellRange range, string keyColumn, string valueColumn)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(range);
        Sheet = sheet;
        Range = range;
        int keyIndex = sheet.FindColumn(range, keyColumn);
        ValueColumn = sheet.FindColumn(range, valueColumn);
        for (int row = range.Top + 1; row <= range.Bottom; row++)
        {
            string key = sheet.At(row, keyIndex).Trim();
            if (key.Length == 0)
            {
                if (Enumerable.Range(range.Left, range.Right - range.Left + 1)
                    .All(column => string.IsNullOrWhiteSpace(sheet.At(row, column))))
                {
                    continue;
                }

                throw new FormatException($"Missing key at {sheet.Name}!{CellRange.Address(row, keyIndex)}.");
            }

            if (!_rows.TryAdd(key, row))
            {
                throw new FormatException($"Duplicate key at {sheet.Name}!{CellRange.Address(row, keyIndex)}.");
            }
        }
    }

    internal decimal ReadNumber(int row) => TableFilter.TryNumber(Sheet.At(row, ValueColumn), out decimal value)
        ? value : throw new FormatException($"Expected a number at {Sheet.Name}!{CellRange.Address(row, ValueColumn)}.");

    /// <summary>Gets the worksheet selected for this input.</summary>
    public TableSheet Sheet { get; }
    /// <summary>Gets the selected rectangle.</summary>
    public CellRange Range { get; }
    internal int ValueColumn { get; }
    internal IReadOnlyDictionary<string, int> Rows => _rows;

    private readonly Dictionary<string, int> _rows = new(StringComparer.Ordinal);
}
