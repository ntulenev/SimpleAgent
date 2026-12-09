using System.Collections.Immutable;

namespace SimpleAgent.Models.Tables;

/// <summary>A range of cells exposed as a single SQL table, including a header row.</summary>
/// <param name="Sheet">The opened worksheet.</param>
/// <param name="Range">The selected cells.</param>
/// <param name="Origin">The document, worksheet and range shown as evidence.</param>
public sealed record QuerySource(TableSheet Sheet, CellRange Range, string Origin);

/// <summary>A bounded SQL statement over a fixed set of opened worksheet ranges.</summary>
public sealed class WorksheetQuery
{
    /// <summary>Validates the statement and snapshots its ordered input sources.</summary>
    /// <param name="sql">One SQLite query.</param>
    /// <param name="sources">The tables in SQL alias order, starting at t1.</param>
    public WorksheetQuery(string sql, IEnumerable<QuerySource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        if (string.IsNullOrWhiteSpace(sql) || sql.Length > MAX_SQL_LENGTH || sql.Contains(NULL_CHARACTER))
        {
            throw new FormatException($"Supply one SQL query of at most {MAX_SQL_LENGTH} characters.");
        }

        Sql = sql;
        Sources = [.. sources.Take(MAX_SOURCES + 1)];
        if (Sources.Length is < 1 or > MAX_SOURCES)
        {
            throw new FormatException($"Select between one and {MAX_SOURCES} worksheet ranges.");
        }

        long cells = 0;
        foreach (var source in Sources)
        {
            var range = source.Range;
            int width = range.Right - range.Left + 1;
            cells += (long)width * (range.Bottom - range.Top + 1);
            if (width > MAX_COLUMNS || range.Right > source.Sheet.Columns || range.Bottom > source.Sheet.Rows ||
                cells > MAX_CELLS)
            {
                throw new FormatException($"Select at most {MAX_COLUMNS} columns per source and {MAX_CELLS} cells total.");
            }
        }
    }

    /// <summary>Gets the exact SQL submitted by the model.</summary>
    public string Sql { get; }
    /// <summary>Gets the sources in SQL alias order.</summary>
    public ImmutableArray<QuerySource> Sources { get; }

    /// <summary>The maximum number of query input ranges.</summary>
    public const int MAX_SOURCES = 3;
    /// <summary>The maximum number of columns per table or query result.</summary>
    public const int MAX_COLUMNS = 64;
    /// <summary>The maximum number of cells loaded across query sources.</summary>
    public const int MAX_CELLS = 20_000;
    private const char NULL_CHARACTER = '\0';
    private const int MAX_SQL_LENGTH = 4096;
}

/// <summary>The projected column names and observed rows of a worksheet query.</summary>
/// <param name="Columns">The ordered result column names.</param>
/// <param name="Rows">The displayed values, retaining SQL nulls.</param>
/// <param name="Truncated">Whether at least one further result row existed.</param>
public sealed record WorksheetQueryResult(ImmutableArray<string> Columns, ImmutableArray<ImmutableArray<string?>> Rows,
    bool Truncated);
