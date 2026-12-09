using System.Collections.Immutable;

namespace SimpleAgent.Models.Tables;

/// <summary>A sheet of cell values in physical row and column order.</summary>
public sealed class TableSheet
{
    /// <summary>Snapshots one worksheet or CSV table.</summary>
    /// <param name="name">The worksheet name.</param>
    /// <param name="rows">The cell values in file order.</param>
    public TableSheet(string name, IEnumerable<IEnumerable<string>> rows)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(rows);
        Name = name;
        _rows = [.. rows.Select(row =>
        {
            ArgumentNullException.ThrowIfNull(row);
            return row.Select(value => value ?? string.Empty).ToImmutableArray();
        })];
        Columns = _rows.IsEmpty ? 0 : _rows.Max(row => row.Length);
    }

    /// <summary>Returns a cell in one-based file coordinates, padding short rows with empty cells.</summary>
    /// <param name="row">The physical row.</param>
    /// <param name="column">The physical column.</param>
    public string At(int row, int column)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(row, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(row, Rows);
        ArgumentOutOfRangeException.ThrowIfLessThan(column, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(column, Columns);
        var cells = _rows[row - 1];
        return column <= cells.Length ? cells[column - 1] : string.Empty;
    }

    /// <summary>Gets the worksheet name.</summary>
    public string Name { get; }
    /// <summary>Gets the number of physical rows.</summary>
    public int Rows => _rows.Length;
    /// <summary>Gets the width of the sheet.</summary>
    public int Columns { get; }

    private readonly ImmutableArray<ImmutableArray<string>> _rows;
}
