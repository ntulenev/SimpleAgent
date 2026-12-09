using System.Globalization;
using System.Text.RegularExpressions;

namespace SimpleAgent.Models.Tables;

/// <summary>A rectangular, one-based range of cells on a sheet.</summary>
public sealed class CellRange
{
    private CellRange(int top, int left, int bottom, int right)
    {
        Top = top;
        Left = left;
        Bottom = bottom;
        Right = right;
    }

    /// <summary>Resolves an A1 reference against the dimensions of the sheet.</summary>
    /// <param name="reference">A single cell, rectangle or null for the full sheet.</param>
    /// <param name="rows">The number of rows on the sheet.</param>
    /// <param name="columns">The number of columns on the sheet.</param>
    public static CellRange Resolve(string? reference, int rows, int columns)
    {
        if (rows < 1 || columns < 1)
        {
            throw new FormatException("The selected sheet is empty.");
        }

        if (reference is null)
        {
            return new CellRange(1, 1, rows, columns);
        }

        var cells = reference.Split(RANGE_SEPARATOR);
        if (cells.Length is < 1 or > 2)
        {
            throw new FormatException("Expected an A1 cell or rectangle, for example A1:C10.");
        }

        var (top, left) = ParseCell(cells[0]);
        var (bottom, right) = ParseCell(cells[^1]);
        if (top > bottom || left > right)
        {
            throw new FormatException($"Requested {reference} has reversed endpoints. Available range: " +
                $"{new CellRange(1, 1, rows, columns)}.");
        }

        if (bottom > rows || right > columns)
        {
            throw new FormatException($"Requested {reference}. Available range: {new CellRange(1, 1, rows, columns)}.");
        }

        return new CellRange(top, left, bottom, right);
    }

    private static (int Row, int Column) ParseCell(string address)
    {
        var match = _cell.Match(address);
        if (!match.Success || !int.TryParse(match.Groups["row"].Value, out int row))
        {
            throw new FormatException("Invalid cell address.");
        }

        long column = 0;
        foreach (char letter in match.Groups["column"].Value.ToUpperInvariant())
        {
            column = column * ALPHABET_SIZE + letter - FIRST_COLUMN + 1;
            if (column > int.MaxValue)
            {
                throw new FormatException("Invalid cell address.");
            }
        }

        return (row, (int)column);
    }

    /// <summary>Formats a physical row and column as an A1 address.</summary>
    /// <param name="row">The one-based physical row.</param>
    /// <param name="column">The one-based physical column.</param>
    public static string Address(int row, int column)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(row);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(column);
        return string.Create(CultureInfo.InvariantCulture, $"{ColumnLabel(column)}{row}");
    }

    private static string ColumnLabel(int column)
    {
        string label = string.Empty;
        while (column > 0)
        {
            column--;
            label = (char)(FIRST_COLUMN + column % ALPHABET_SIZE) + label;
            column /= ALPHABET_SIZE;
        }

        return label;
    }

    /// <inheritdoc/>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Address(Top, Left)}:{Address(Bottom, Right)}");

    /// <summary>Gets the first row.</summary>
    public int Top { get; }
    /// <summary>Gets the first column.</summary>
    public int Left { get; }
    /// <summary>Gets the last row.</summary>
    public int Bottom { get; }
    /// <summary>Gets the last column.</summary>
    public int Right { get; }

    private const int ALPHABET_SIZE = 26;
    private const char FIRST_COLUMN = 'A';
    private const char RANGE_SEPARATOR = ':';
    private static readonly Regex _cell = new(@"\A(?<column>[a-zA-Z]+)(?<row>[1-9][0-9]*)\z");
}
