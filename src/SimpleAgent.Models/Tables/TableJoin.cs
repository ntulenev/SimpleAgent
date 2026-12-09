namespace SimpleAgent.Models.Tables;

/// <summary>Matches left records to a unique right-hand lookup and retains the projected cells.</summary>
public sealed class TableJoin
{
    /// <summary>Performs an inner join in left-row order using trimmed, case-sensitive text keys.</summary>
    /// <param name="left">The records to match, which may repeat a key.</param>
    /// <param name="right">The lookup whose keys must be unique.</param>
    public TableJoin(JoinSource left, JoinSource right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var lookup = right.Sheet.IndexUnique(right.Range, right.KeyColumn);
        var used = new HashSet<int>();
        string[] headers = [KEY_HEADER, .. left.Values(left.Range.Top).Select(name => LEFT_PREFIX + name.Trim()),
            .. right.Values(right.Range.Top).Select(name => RIGHT_PREFIX + name.Trim())];
        List<string[]> rows = [headers];
        int missed = 0;
        foreach (var (key, row) in left.Sheet.KeyedRows(left.Range, left.KeyColumn))
        {
            if (!lookup.TryGetValue(key, out int lookupRow))
            {
                missed++;
                continue;
            }

            if ((rows.Count + 1) * headers.Length > MAX_CELLS)
            {
                throw new FormatException("Join exceeds 50,000 cells. Narrow the source ranges or projected columns.");
            }

            used.Add(lookupRow);
            rows.Add([key, .. left.Values(row), .. right.Values(lookupRow)]);
        }

        Result = new TableSheet("Joined", rows);
        LeftOnly = missed;
        RightOnly = lookup.Count - used.Count;
    }

    /// <summary>Gets the matching rows with the key and side-qualified column headers.</summary>
    public TableSheet Result { get; }
    /// <summary>Gets the number of left records with no matching right key.</summary>
    public int LeftOnly { get; }
    /// <summary>Gets the number of unused right records.</summary>
    public int RightOnly { get; }

    private const int MAX_CELLS = 50_000;
    private const string KEY_HEADER = "key";
    private const string LEFT_PREFIX = "left.";
    private const string RIGHT_PREFIX = "right.";
}
