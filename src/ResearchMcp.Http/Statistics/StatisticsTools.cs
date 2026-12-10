using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace ResearchMcp.Http.Statistics;

/// <summary>Summarizes scalar measurements extracted from sources.</summary>
[McpServerToolType]
internal static class StatisticsTools
{
    /// <summary>Computes the count, range endpoints, arithmetic mean, and median of finite numbers.</summary>
    /// <param name="values">The values to summarize, all expressed in the same unit.</param>
    [McpServerTool(Name = "summarize_numbers", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Summarize a nonempty list of numbers in a common unit. " +
        "Returns the count, minimum, maximum, arithmetic mean and median.")]
    public static NumberSummary Summarize(
        [Description("List of finite numeric values measured in the same unit.")] double[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length == 0 || !values.All(double.IsFinite))
        {
            throw new McpException("Supply at least one finite number.");
        }

        double[] sorted = values.Order().ToArray();
        double minimum = sorted[0];
        double maximum = sorted[^1];
        double scale = Math.Max(Math.Abs(minimum), Math.Abs(maximum));
        double mean = Mean(sorted, scale);

        double lowerMiddle = sorted[(sorted.Length - 1) / VALUES_PER_MIDPOINT];
        double upperMiddle = sorted[sorted.Length / VALUES_PER_MIDPOINT];
        return new NumberSummary(sorted.Length, minimum, maximum, mean, Midpoint(lowerMiddle, upperMiddle));
    }

    private static double Mean(double[] values, double scale)
    {
        if (scale == 0)
        {
            return 0;
        }

        // Scaling avoids overflow, and the correction preserves terms lost when adding unequal magnitudes.
        double sum = 0;
        double correction = 0;
        foreach (double value in values)
        {
            double term = value / scale;
            double next = sum + term;
            correction += Math.Abs(sum) >= Math.Abs(term) ? (sum - next) + term : (term - next) + sum;
            sum = next;
        }

        return ((sum + correction) / values.Length) * scale;
    }

    private static double Midpoint(double lower, double upper)
    {
        const double maxValueBeforeHalving = double.MaxValue / VALUES_PER_MIDPOINT;
        return Math.Abs(lower) <= maxValueBeforeHalving && Math.Abs(upper) <= maxValueBeforeHalving
            ? (lower + upper) / VALUES_PER_MIDPOINT
            : lower / VALUES_PER_MIDPOINT + upper / VALUES_PER_MIDPOINT;
    }

    /// <summary>Reports descriptive statistics in the same unit as the inputs.</summary>
    /// <param name="Count">The number of supplied values.</param>
    /// <param name="Minimum">The smallest value.</param>
    /// <param name="Maximum">The largest value.</param>
    /// <param name="Mean">The arithmetic mean, computed at double precision.</param>
    /// <param name="Median">The middle value or the midpoint of the two middle values.</param>
    public sealed record NumberSummary(int Count, double Minimum, double Maximum, double Mean, double Median);

    private const int VALUES_PER_MIDPOINT = 2;
}
