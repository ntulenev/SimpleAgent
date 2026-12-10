using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace ResearchMcp.Calendar;

/// <summary>Counts calendar days for date-based research and scheduling questions.</summary>
[McpServerToolType]
internal static class CalendarTools
{
    /// <summary>Counts how often each day of the week occurs between two inclusive dates.</summary>
    /// <param name="start">The first date to count.</param>
    /// <param name="end">The last date to count.</param>
    [McpServerTool(Name = "weekday_counts", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Count occurrences of each weekday in an inclusive Gregorian calendar range. " +
        "Use this for questions such as how many Mondays or weekend days occur between two dates.")]
    public static WeekdayCounts Count(
        [Description("First date, inclusive, in YYYY-MM-DD format.")] DateOnly start,
        [Description("Last date, inclusive, in YYYY-MM-DD format.")] DateOnly end)
    {
        if (end < start)
        {
            throw new McpException("The end date must be on or after the start date.");
        }

        int total = end.DayNumber - start.DayNumber + 1;
        int fullWeeks = Math.DivRem(total, _daysPerWeek, out int remainingDays);
        return new WeekdayCounts(total, Occurrences(DayOfWeek.Monday), Occurrences(DayOfWeek.Tuesday),
            Occurrences(DayOfWeek.Wednesday), Occurrences(DayOfWeek.Thursday), Occurrences(DayOfWeek.Friday),
            Occurrences(DayOfWeek.Saturday), Occurrences(DayOfWeek.Sunday));

        int Occurrences(DayOfWeek day)
        {
            int offset = ((int)day - (int)start.DayOfWeek + _daysPerWeek) % _daysPerWeek;
            return fullWeeks + (offset < remainingDays ? 1 : 0);
        }
    }

    /// <summary>Reports the total days and the count for each day of the week.</summary>
    /// <param name="TotalDays">The number of dates in the inclusive range.</param>
    /// <param name="Monday">The number of Mondays.</param>
    /// <param name="Tuesday">The number of Tuesdays.</param>
    /// <param name="Wednesday">The number of Wednesdays.</param>
    /// <param name="Thursday">The number of Thursdays.</param>
    /// <param name="Friday">The number of Fridays.</param>
    /// <param name="Saturday">The number of Saturdays.</param>
    /// <param name="Sunday">The number of Sundays.</param>
    public sealed record WeekdayCounts(int TotalDays, int Monday, int Tuesday, int Wednesday, int Thursday,
        int Friday, int Saturday, int Sunday);

    private static readonly int _daysPerWeek = Enum.GetValues<DayOfWeek>().Length;
}
