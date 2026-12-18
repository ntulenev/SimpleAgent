using System.Globalization;
using SimpleAgent.Models.Tables;

namespace SimpleAgent.Models.Runs;

/// <summary>A local check of one observable condition against the source actually read.</summary>
public sealed class TaskCheckpoint
{
    private TaskCheckpoint(string requirement, string source, bool verified, string evidence)
    {
        ArgumentNullException.ThrowIfNull(requirement);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(evidence);
        Requirement = requirement;
        Source = source;
        Verified = verified;
        Evidence = evidence.Length <= MAX_EVIDENCE ? evidence : evidence[..MAX_EVIDENCE] + "…";
    }

    /// <summary>Checks an expected literal in the excerpt returned by a reader.</summary>
    /// <param name="marker">The text requested as evidence.</param>
    /// <param name="source">The document or final page URL.</param>
    /// <param name="excerpt">The text returned by the reader.</param>
    public static TaskCheckpoint ForText(string marker, string source, string excerpt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(marker);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentNullException.ThrowIfNull(excerpt);
        if (marker.Length > MAX_MARKER_LENGTH)
        {
            throw new FormatException($"A checkpoint marker can contain up to {MAX_MARKER_LENGTH} characters.");
        }

        int index = excerpt.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        return new($"Find '{marker}'", source, index >= 0, index < 0 ? "Marker missing from the returned excerpt."
            : excerpt.Substring(index, Math.Min(MAX_EVIDENCE, excerpt.Length - index)))
        { Marker = marker };
    }

    /// <summary>Checks that a read contains the physical bottom-right cell and records its observed value.</summary>
    /// <param name="source">The selected document and worksheet.</param>
    /// <param name="sheet">The actual worksheet snapshot.</param>
    /// <param name="read">The admitted range, or null when the read failed.</param>
    public static TaskCheckpoint ForLastCell(string source, TableSheet sheet, CellRange? read)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentNullException.ThrowIfNull(sheet);
        string address = CellRange.Address(sheet.Rows, sheet.Columns);
        if (read is null)
        {
            return new($"Read {source}!{address}", source, false, $"Retry table_read at {address}.");
        }

        bool covered = read.Bottom == sheet.Rows && read.Right == sheet.Columns;
        return new($"Read {source}!{address}", source, covered, covered
            ? $"{address} = {sheet.At(sheet.Rows, sheet.Columns)}" : $"Read {read}. Retry table_read at {address}.");
    }

    /// <summary>Finds the largest numeric aggregate across all returned groups and identifies ties.</summary>
    /// <param name="source">The document ranges used to compute the groups.</param>
    /// <param name="grouping">The operation, grouping column and applied filters.</param>
    /// <param name="values">The complete aggregate result before display truncation.</param>
    public static TaskCheckpoint? ForGroups(string source, string grouping,
        IReadOnlyDictionary<string, decimal?> values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(grouping);
        ArgumentNullException.ThrowIfNull(values);
        decimal? maximum = values.Values.Max();
        if (maximum is null)
        {
            return null;
        }

        var winners = values.Where(pair => pair.Value == maximum).Select(pair => pair.Key).ToArray();
        string value = maximum.Value.ToString("G29", CultureInfo.InvariantCulture);
        string finding = winners.Length == 1 ? $"{winners[0]} = {value}"
            : $"{winners.Length} groups tied at {value} · {string.Join(", ", winners.Take(MAX_TIE_PREVIEW))}";
        return new(grouping, source, true, finding);
    }

    /// <summary>Gets the exact text sought by a literal reader check, if any.</summary>
    public string? Marker { get; private init; }

    /// <summary>Gets the condition checked against the observed data.</summary>
    public string Requirement { get; }
    /// <summary>Gets the source used by the local reader.</summary>
    public string Source { get; }
    /// <summary>Gets whether the condition was satisfied.</summary>
    public bool Verified { get; }
    /// <summary>Gets the bounded observed value or the reason the condition failed.</summary>
    public string Evidence { get; }

    /// <summary>Maximum length of a user-specified literal to seek in an excerpt.</summary>
    public const int MAX_MARKER_LENGTH = 100;
    private const int MAX_EVIDENCE = 180;
    private const int MAX_TIE_PREVIEW = 3;
}
