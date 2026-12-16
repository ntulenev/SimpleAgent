using System.Collections.Immutable;
using SimpleAgent.Models.Tables;

namespace SimpleAgent.Models.Documents;

/// <summary>Indexes record arrays from one JSON document by their exact, rooted paths.</summary>
public sealed class JsonRecordIndex
{
    private JsonRecordIndex(ImmutableArray<TableSheet> arrays, string? error)
    {
        Arrays = arrays;
        Error = error;
    }

    /// <summary>Creates a queryable index of uniquely addressed arrays with field names in the first row.</summary>
    /// <param name="arrays">The projected record arrays, in document order.</param>
    public static JsonRecordIndex FromArrays(IEnumerable<TableSheet> arrays)
    {
        ArgumentNullException.ThrowIfNull(arrays);
        var snapshot = arrays.ToImmutableArray();
        if (snapshot.IsEmpty || snapshot.Any(array => array is null || array.Rows <= HEADER_ROWS
            || array.Columns == 0) ||
            snapshot.DistinctBy(array => array.Name, StringComparer.Ordinal).Count() != snapshot.Length)
        {
            throw new ArgumentException("Expected nonempty record arrays with distinct paths.", nameof(arrays));
        }

        return new JsonRecordIndex(snapshot, null);
    }

    /// <summary>Retains the reason that the document is available only through the raw text reader.</summary>
    /// <param name="reason">The parsing or projection diagnostic.</param>
    public static JsonRecordIndex Unavailable(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new JsonRecordIndex([], reason);
    }

    /// <summary>Gets the complete projected arrays, in source order.</summary>
    public ImmutableArray<TableSheet> Arrays { get; }
    /// <summary>Gets the reason a structured view could not be built.</summary>
    public string? Error { get; }

    private const int HEADER_ROWS = 1;
}
