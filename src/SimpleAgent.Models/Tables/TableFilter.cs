using System.Globalization;

namespace SimpleAgent.Models.Tables;

/// <summary>Compares a cell in one named column to the requested filter value.</summary>
public sealed class TableFilter
{
    /// <summary>Validates a predicate independently of the sheet's data.</summary>
    /// <param name="column">The column header.</param>
    /// <param name="operation">One of eq, ne, lt, le, gt, ge or contains.</param>
    /// <param name="value">The expected text or invariant decimal.</param>
    public TableFilter(string column, string operation, string value)
    {
        if (string.IsNullOrWhiteSpace(column) || operation is not ("eq" or "ne" or "lt" or "le" or "gt" or "ge"
            or "contains"))
        {
            throw new FormatException("Expected a column name and a valid table filter operator.");
        }

        ArgumentNullException.ThrowIfNull(value);
        Column = column;
        Operator = operation;
        Value = value;
    }

    /// <summary>Gets the column to inspect.</summary>
    public string Column { get; }
    private string Operator { get; }
    private string Value { get; }

    internal bool Matches(string cell)
    {
        int comparison = TryNumber(cell, out var left) && TryNumber(Value, out var right)
            ? left.CompareTo(right) : string.Compare(cell, Value, StringComparison.OrdinalIgnoreCase);
        return Operator switch
        {
            "eq" => comparison == 0,
            "ne" => comparison != 0,
            "lt" => comparison < 0,
            "le" => comparison <= 0,
            "gt" => comparison > 0,
            "ge" => comparison >= 0,
            "contains" => cell.Contains(Value, StringComparison.OrdinalIgnoreCase),
            _ => throw new FormatException("Unknown table filter operator.")
        };
    }

    internal static bool TryNumber(string input, out decimal value) =>
        decimal.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
