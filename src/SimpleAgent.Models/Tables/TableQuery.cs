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
    {
        if (operation is not ("count" or "sum" or "min" or "max" or "average"))
        {
            throw new FormatException("Unknown table aggregate.");
        }

        int Column(string? name)
        {
            var indices = Enumerable.Range(range.Left, range.Right - range.Left + 1)
                .Where(i => name is not null && string.Equals(sheet.At(range.Top, i).Trim(), name.Trim(),
                    StringComparison.OrdinalIgnoreCase)).ToArray();
            return indices.Length == 1 ? indices[0] :
                throw new FormatException($"Expected one header named '{name}' in {range}.");
        }

        var predicates = filters.Select(filter => (Index: Column(filter.Column), Filter: filter)).ToArray();
        int numberColumn = operation == "count" ? 0 : Column(valueColumn);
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

    private static decimal? Aggregate(string operation, List<decimal> numbers) => operation switch
    {
        "count" => numbers.Count,
        "sum" => numbers.Sum(),
        _ when numbers.Count == 0 => null,
        "min" => numbers.Min(),
        "max" => numbers.Max(),
        _ => numbers.Average()
    };
}
