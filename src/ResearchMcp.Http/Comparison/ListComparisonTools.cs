using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace ResearchMcp.Http.Comparison;

/// <summary>Compares lists of labels extracted from different sources.</summary>
[McpServerToolType]
internal static class ListComparisonTools
{
    /// <summary>Identifies shared values and values unique to each input list.</summary>
    /// <param name="left">The labels from the first source.</param>
    /// <param name="right">The labels from the second source.</param>
    /// <param name="ignoreCase">Whether labels that differ only by letter case are equal.</param>
    [McpServerTool(Name = "compare_lists", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Compare two lists of labels to find shared values and values present only in one source. " +
        "Duplicate values are counted once. Results are ordered by value.")]
    public static ListComparison Compare(
        [Description("List of nonblank values from the first source.")] string[] left,
        [Description("List of nonblank values from the second source.")] string[] right,
        [Description("Treat values that differ only by case as equal. Defaults to false.")] bool ignoreCase = false)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (left.Any(string.IsNullOrWhiteSpace) || right.Any(string.IsNullOrWhiteSpace))
        {
            throw new McpException("Every list entry must be a nonblank string.");
        }

        var comparison = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var leftValues = left.ToHashSet(comparison);
        var rightValues = right.ToHashSet(comparison);
        return new ListComparison(
            leftValues.Where(rightValues.Contains).Order(comparison).ToArray(),
            leftValues.Where(value => !rightValues.Contains(value)).Order(comparison).ToArray(),
            rightValues.Where(value => !leftValues.Contains(value)).Order(comparison).ToArray());
    }

    /// <summary>Reports each distinct value in exactly one comparison group.</summary>
    /// <param name="Shared">Values found in both inputs, using the spelling from the first list.</param>
    /// <param name="OnlyLeft">Values found only in the first list.</param>
    /// <param name="OnlyRight">Values found only in the second list.</param>
    public sealed record ListComparison(IReadOnlyList<string> Shared, IReadOnlyList<string> OnlyLeft,
        IReadOnlyList<string> OnlyRight);
}
