namespace SimpleAgent.Models.Time;

/// <summary>A verified zone conversion or elapsed interval with the evidence used by the inspector and model.</summary>
public sealed class TimeCalculation
{
    private TimeCalculation(ZonedMoment start, ZonedMoment end, TimeSpan? elapsed)
    {
        _start = start;
        _end = end;
        _elapsed = elapsed;
    }

    /// <summary>Converts a resolved instant to the destination zone.</summary>
    /// <param name="start">The resolved source time.</param>
    /// <param name="destination">The destination time-zone identifier.</param>
    public static TimeCalculation Convert(ZonedMoment start, string destination)
    {
        ArgumentNullException.ThrowIfNull(start);
        return new TimeCalculation(start, start.InZone(destination), null);
    }

    /// <summary>Measures the actual duration between two resolved instants.</summary>
    /// <param name="start">The starting instant.</param>
    /// <param name="end">The ending instant, at or after the start.</param>
    public static TimeCalculation Between(ZonedMoment start, ZonedMoment end)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(end);
        TimeSpan elapsed = end.Value - start.Value;
        if (elapsed < TimeSpan.Zero)
        {
            throw new FormatException("The end instant precedes the start. Check the dates and zones.");
        }

        return new TimeCalculation(start, end, elapsed);
    }

    private static string Hours(TimeSpan duration) =>
        FormattableString.Invariant($"{duration.TotalHours:0.######} h ({duration:c})");

    /// <summary>Gets the resolved local and UTC times and any measured duration in display order.</summary>
    public IEnumerable<(string Label, string Value)> Evidence
    {
        get
        {
            if (_elapsed is not { } elapsed)
            {
                yield return ("Source time", _start.Label);
                yield return ("UTC instant", _start.UtcLabel);
                yield return ("Destination", _end.Label);
                yield break;
            }

            yield return ("Start", _start.Label);
            yield return ("End", _end.Label);
            yield return ("UTC interval", $"{_start.UtcLabel} → {_end.UtcLabel}");
            if (_start.Zone.Id == _end.Zone.Id && _start.Value.Offset != _end.Value.Offset)
            {
                yield return ("Wall clock", Hours(_end.Value.DateTime - _start.Value.DateTime));
            }

            yield return ("Elapsed", Hours(elapsed));
        }
    }

    /// <summary>Gets whether this calculation converts one instant between time zones.</summary>
    public bool IsConversion => _elapsed is null;

    private readonly ZonedMoment _start;
    private readonly ZonedMoment _end;
    private readonly TimeSpan? _elapsed;
}
