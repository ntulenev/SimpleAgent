namespace SimpleAgent.Models.Tables;

/// <summary>Applies column filters and decimal aggregates to rows below a header.</summary>
public static class TableQuery
{
    /// <summary>Computes an aggregate per group and counts the rows that passed every filter.</summary>
    /// <param name="sheet">The selected sheet.</param>
    /// <param name="range">The rectangle whose first row supplies column names.</param>
    /// <param name="filters">The predicates combined with AND.</param>
    /// <param name="operation">The count, sum, min, max or average aggregate.</param>
    /// <param name="valueColumn">The numeric column for aggregates other than count.</param>
    /// <param name="groupBy">The optional grouping column.</param>
    public static (int Matched, IReadOnlyDictionary<string, decimal?> Values) Execute(TableSheet sheet,
        CellRange range, IReadOnlyList<TableFilter> filters, string operation, string? valueColumn, string? groupBy)
        => Execute(sheet, range, filters, ParseOperation(operation), valueColumn, groupBy);

    /// <summary>Computes an aggregate per group and counts the rows that passed every filter.</summary>
    /// <param name="sheet">The selected sheet.</param>
    /// <param name="range">The rectangle whose first row supplies column names.</param>
    /// <param name="filters">The predicates combined with AND.</param>
    /// <param name="operation">The count, sum, min, max or average aggregate.</param>
    /// <param name="valueColumn">The numeric column for aggregates other than count.</param>
    /// <param name="groupBy">The optional grouping column.</param>
    public static (int Matched, IReadOnlyDictionary<string, decimal?> Values) Execute(TableSheet sheet,
        CellRange range, IReadOnlyList<TableFilter> filters, TableAggregate operation, string? valueColumn,
        string? groupBy)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(range);
        ArgumentNullException.ThrowIfNull(filters);
        if (!Enum.IsDefined(operation))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        int Column(string? name)
        {
            var indices = Enumerable.Range(range.Left, range.Right - range.Left + 1)
                .Where(i => name is not null && string.Equals(sheet.At(range.Top, i).Trim(), name.Trim(),
                    StringComparison.OrdinalIgnoreCase)).ToArray();
            return indices.Length == 1 ? indices[0] :
                throw new FormatException($"Expected one header named '{name}' in {range}.");
        }

        var predicates = filters.Select(filter =>
        {
            ArgumentNullException.ThrowIfNull(filter);
            return (Index: Column(filter.Column), Filter: filter);
        }).ToArray();
        int numberColumn = operation == TableAggregate.Count ? 0 : Column(valueColumn);
        int groupColumn = groupBy is null ? 0 : Column(groupBy);
        var groups = new Dictionary<string, List<decimal>>(StringComparer.Ordinal);
        if (groupBy is null)
        {
            groups[string.Empty] = [];
        }

        int matched = 0;
        for (int row = range.Top + 1; row <= range.Bottom; row++)
        {
            bool empty = Enumerable.Range(range.Left, range.Right - range.Left + 1)
                .All(index => string.IsNullOrWhiteSpace(sheet.At(row, index)));
            if (empty || predicates.Any(p => !p.Filter.Matches(sheet.At(row, p.Index))))
            {
                continue;
            }

            matched++;
            string group = groupColumn == 0 ? string.Empty : sheet.At(row, groupColumn);
            if (!groups.TryGetValue(group, out var numbers))
            {
                groups[group] = numbers = [];
            }

            if (numberColumn == 0)
            {
                numbers.Add(1);
                continue;
            }

            string cell = sheet.At(row, numberColumn);
            if (!string.IsNullOrWhiteSpace(cell))
            {
                numbers.Add(TableFilter.TryNumber(cell, out var number) ? number :
                    throw new FormatException($"Expected a number in '{valueColumn}' at row {row}."));
            }
        }

        var results = groups.ToDictionary(g => g.Key, g => Aggregate(operation, g.Value));
        return (matched, results);
    }

    private static decimal? Aggregate(TableAggregate operation, List<decimal> numbers) => operation switch
    {
        TableAggregate.Count => numbers.Count,
        TableAggregate.Sum => numbers.Sum(),
        _ when numbers.Count == 0 => null,
        TableAggregate.Min => numbers.Min(),
        TableAggregate.Max => numbers.Max(),
        TableAggregate.Average => numbers.Average(),
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };

    /// <summary>Parses an aggregate name using the same vocabulary advertised to the model.</summary>
    /// <param name="name">The case-sensitive operation name.</param>
    public static TableAggregate ParseOperation(string name) =>
        name is not null && _operations.TryGetValue(name, out var operation) ? operation :
            throw new FormatException("Unknown table aggregate.");

    /// <summary>Gets the aggregate names accepted by the table query.</summary>
    public static IEnumerable<string> OperationNames => _operations.Keys;

    private static readonly Dictionary<string, TableAggregate> _operations = Enum.GetValues<TableAggregate>()
        .ToDictionary(operation => operation.ToString().ToLowerInvariant(), StringComparer.Ordinal);
}
