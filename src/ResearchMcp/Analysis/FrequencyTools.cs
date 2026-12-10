using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace ResearchMcp.Analysis;

/// <summary>Groups and ranks repeated labels collected from evidence.</summary>
[McpServerToolType]
internal static class FrequencyTools
{
    /// <summary>Counts matching values and ranks them by descending frequency.</summary>
    /// <param name="values">The list of labels to count, with one entry per occurrence.</param>
    /// <param name="ignoreCase">Whether to group labels that differ only by letter case.</param>
    /// <param name="limit">The maximum number of ranked entries to return.</param>
    [McpServerTool(Name = "rank_frequencies", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Rank labels such as names, categories, or places by frequency. " +
        "Pass each occurrence separately. Returns the total and distinct counts plus the highest-ranked entries.")]
    public static FrequencyRanking Rank(
        [Description("List of nonblank values, with one value per source occurrence.")] string[] values,
        [Description("Group values that differ only by case. Defaults to false.")] bool ignoreCase = false,
        [Description("Maximum number of ranked entries to return, from 1 to 100.")] int limit = DEFAULT_LIMIT)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Any(string.IsNullOrWhiteSpace))
        {
            throw new McpException("Every value must be a nonblank string.");
        }

        if (limit is < MIN_LIMIT or > MAX_LIMIT)
        {
            throw new McpException($"The limit must be between {MIN_LIMIT} and {MAX_LIMIT}.");
        }

        var comparison = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var groups = values.GroupBy(value => value, comparison).ToArray();
        var entries = groups.Select(group => new FrequencyEntry(group.Key, group.Count()))
            .OrderByDescending(entry => entry.Count)
            .ThenBy(entry => entry.Value, comparison)
            .Take(limit)
            .ToArray();
        return new FrequencyRanking(values.Length, groups.Length, entries);
    }

    /// <summary>Reports the full input counts and the requested portion of the ranking.</summary>
    /// <param name="TotalCount">The number of supplied values before grouping.</param>
    /// <param name="DistinctCount">The number of groups before applying the output limit.</param>
    /// <param name="Entries">The most frequent values in rank order.</param>
    public sealed record FrequencyRanking(int TotalCount, int DistinctCount, IReadOnlyList<FrequencyEntry> Entries);

    /// <summary>Reports the number of occurrences represented by a group.</summary>
    /// <param name="Value">The spelling of the first supplied value in the group.</param>
    /// <param name="Count">The number of times a matching value occurred.</param>
    public sealed record FrequencyEntry(string Value, int Count);

    private const int DEFAULT_LIMIT = 20;
    private const int MIN_LIMIT = 1;
    private const int MAX_LIMIT = 100;
}
