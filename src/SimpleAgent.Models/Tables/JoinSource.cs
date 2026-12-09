using System.Collections.Immutable;

namespace SimpleAgent.Models.Tables;

/// <summary>Selects a join key and the columns contributed by one source range.</summary>
public sealed class JoinSource
{
    /// <summary>Resolves each requested column against the range's physical header row.</summary>
    /// <param name="sheet">The source worksheet snapshot.</param>
    /// <param name="range">The source rectangle including its headers.</param>
    /// <param name="keyColumn">The header of the matching key.</param>
    /// <param name="columns">The projected column headers in output order.</param>
    public JoinSource(TableSheet sheet, CellRange range, string keyColumn, IEnumerable<string> columns)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(range);
        ArgumentNullException.ThrowIfNull(columns);
        if (string.IsNullOrWhiteSpace(keyColumn))
        {
            throw new FormatException("Select a named key column for each join source.");
        }

        Sheet = sheet;
        Range = range;
        KeyColumn = sheet.FindColumn(range, keyColumn);
        var selected = columns.Take(MAX_COLUMNS + 1).ToArray();
        if (selected.Length > MAX_COLUMNS || selected.Any(string.IsNullOrWhiteSpace))
        {
            throw new FormatException($"Select at most {MAX_COLUMNS} named columns on each side.");
        }

        Columns = [.. selected.Select(name => sheet.FindColumn(range, name))];
        if (Columns.Distinct().Count() != Columns.Length)
        {
            throw new FormatException("Select each projected column once per side.");
        }
    }

    internal IEnumerable<string> Values(int row) => Columns.Select(column => Sheet.At(row, column));

    internal TableSheet Sheet { get; }
    internal CellRange Range { get; }
    internal int KeyColumn { get; }
    private ImmutableArray<int> Columns { get; }

    /// <summary>Maximum columns projected from each input, in addition to the shared key.</summary>
    public const int MAX_COLUMNS = 8;
}
