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
        if (string.IsNullOrWhiteSpace(column) || operation is null ||
            !_operators.TryGetValue(operation, out var comparison))
        {
            throw new FormatException("Expected a column name and a valid table filter operator.");
        }

        ArgumentNullException.ThrowIfNull(value);
        Column = column;
        Operator = comparison;
        Value = value;
    }

    /// <summary>Gets the column to inspect.</summary>
    public string Column { get; }
    /// <summary>Gets the operator names accepted by this filter.</summary>
    public static IEnumerable<string> OperatorNames => _operators.Keys;
    private Comparison Operator { get; }
    private string Value { get; }

    internal bool Matches(string cell)
    {
        int comparison = TryNumber(cell, out var left) && TryNumber(Value, out var right)
            ? left.CompareTo(right) : string.Compare(cell, Value, StringComparison.OrdinalIgnoreCase);
        return Operator switch
        {
            Comparison.Equal => comparison == 0,
            Comparison.NotEqual => comparison != 0,
            Comparison.LessThan => comparison < 0,
            Comparison.LessThanOrEqual => comparison <= 0,
            Comparison.GreaterThan => comparison > 0,
            Comparison.GreaterThanOrEqual => comparison >= 0,
            Comparison.Contains => cell.Contains(Value, StringComparison.OrdinalIgnoreCase),
            _ => throw new FormatException("Unknown table filter operator.")
        };
    }

    internal static bool TryNumber(string input, out decimal value) =>
        decimal.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    /// <summary>Identifies a validated cell comparison independent of its wire spelling.</summary>
    private enum Comparison
    {
        Equal,
        NotEqual,
        LessThan,
        LessThanOrEqual,
        GreaterThan,
        GreaterThanOrEqual,
        Contains
    }

    private static readonly Dictionary<string, Comparison> _operators = new(StringComparer.Ordinal)
    {
        ["eq"] = Comparison.Equal,
        ["ne"] = Comparison.NotEqual,
        ["lt"] = Comparison.LessThan,
        ["le"] = Comparison.LessThanOrEqual,
        ["gt"] = Comparison.GreaterThan,
        ["ge"] = Comparison.GreaterThanOrEqual,
        ["contains"] = Comparison.Contains
    };
}
