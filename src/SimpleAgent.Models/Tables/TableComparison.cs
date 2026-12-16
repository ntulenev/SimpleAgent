using System.Collections.Immutable;

namespace SimpleAgent.Models.Tables;

/// <summary>Ranks signed changes between observations with the same key in two tables.</summary>
public sealed class TableComparison
{
    private TableComparison(int matched, int leftOnly, int rightOnly, int undefined, bool percentage,
        ImmutableArray<RankedChange> rows)
    {
        Matched = matched;
        LeftOnly = leftOnly;
        RightOnly = rightOnly;
        Undefined = undefined;
        Percentage = percentage;
        Rows = rows;
    }

    /// <summary>Joins unique keys, ranks defined changes and retains up to the requested row count.</summary>
    /// <param name="left">The baseline observations.</param>
    /// <param name="right">The comparison observations.</param>
    /// <param name="percentage">Whether to divide the change by the baseline and express it as a percentage.</param>
    /// <param name="descending">Whether to return the largest changes first.</param>
    /// <param name="limit">The maximum number of ranked rows to return.</param>
    public static TableComparison Rank(ComparisonTable left, ComparisonTable right, bool percentage,
        bool descending, int limit)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (limit is < 1 or > MAX_RESULTS)
        {
            throw new FormatException($"Choose between 1 and {MAX_RESULTS} results.");
        }

        int matched = 0;
        var changes = new List<RankedChange>();
        foreach (var (key, leftRow) in left.Rows)
        {
            if (!right.Rows.TryGetValue(key, out int rightRow))
            {
                continue;
            }

            matched++;
            decimal before = left.ReadNumber(leftRow);
            decimal after = right.ReadNumber(rightRow);
            if (percentage && before == 0)
            {
                continue;
            }

            decimal change = after - before;
            if (percentage)
            {
                change = change / before * PERCENT_SCALE;
            }

            changes.Add(new RankedChange(key, before, after, change, CellRange.Address(leftRow, left.ValueColumn),
                CellRange.Address(rightRow, right.ValueColumn)));
        }

        var sorted = descending ? changes.OrderByDescending(row => row.Change) : changes.OrderBy(row => row.Change);
        return new TableComparison(matched, left.Rows.Count - matched, right.Rows.Count - matched,
            matched - changes.Count, percentage, [.. sorted.ThenBy(row => row.Key,
                StringComparer.Ordinal).Take(limit)]);
    }

    /// <summary>Gets the number of keys present on both sides.</summary>
    public int Matched { get; }
    /// <summary>Gets the number of baseline keys absent from the comparison.</summary>
    public int LeftOnly { get; }
    /// <summary>Gets the number of comparison keys absent from the baseline.</summary>
    public int RightOnly { get; }
    /// <summary>Gets the number of zero baselines omitted from percentage rankings.</summary>
    public int Undefined { get; }
    /// <summary>Gets whether the changes are percentages.</summary>
    public bool Percentage { get; }
    /// <summary>Gets the ranked observations with their original worksheet coordinates.</summary>
    public ImmutableArray<RankedChange> Rows { get; }

    /// <summary>The maximum number of observations returned in one call.</summary>
    public const int MAX_RESULTS = 10;
    private const decimal PERCENT_SCALE = 100m;
}
