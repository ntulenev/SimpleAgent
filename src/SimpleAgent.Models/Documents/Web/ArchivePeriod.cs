using System.Globalization;

namespace SimpleAgent.Models.Documents;

/// <summary>An inclusive UTC calendar interval for selecting a historical page capture.</summary>
public sealed class ArchivePeriod
{
    /// <summary>Creates a closed interval with the earlier date first.</summary>
    /// <param name="from">The first permitted capture day.</param>
    /// <param name="to">The last permitted capture day.</param>
    public ArchivePeriod(DateOnly from, DateOnly to)
    {
        if (to < from)
        {
            throw new FormatException("The end date must be on or after the start date.");
        }

        From = from;
        To = to;
    }

    /// <summary>Parses calendar dates supplied by the archive tool.</summary>
    /// <param name="from">The first day in ISO date format.</param>
    /// <param name="to">The last day in ISO date format.</param>
    public static ArchivePeriod Parse(string from, string to)
    {
        if (!DateOnly.TryParseExact(from, ISO_DATE, CultureInfo.InvariantCulture, DateTimeStyles.None, out var first)
            || !DateOnly.TryParseExact(to, ISO_DATE, CultureInfo.InvariantCulture, DateTimeStyles.None, out var last))
        {
            throw new FormatException("Supply both dates as YYYY-MM-DD.");
        }

        return new(first, last);
    }

    /// <summary>Checks whether the instant falls within the requested UTC days.</summary>
    /// <param name="instant">The actual archive timestamp.</param>
    public bool Contains(DateTimeOffset instant)
    {
        var date = DateOnly.FromDateTime(instant.UtcDateTime);
        return date >= From && date <= To;
    }

    /// <summary>Gets the first permitted day.</summary>
    public DateOnly From { get; }
    /// <summary>Gets the last permitted day.</summary>
    public DateOnly To { get; }

    private const string ISO_DATE = "yyyy-MM-dd";
}
