using System.Globalization;

namespace SimpleAgent.Models.Time;

/// <summary>A local timestamp resolved to one instant by the rules of its named time zone.</summary>
public sealed class ZonedMoment
{
    private ZonedMoment(DateTimeOffset value, TimeZoneInfo zone)
    {
        Value = value;
        Zone = zone;
    }

    /// <summary>Resolves a local ISO timestamp, using an explicit offset during an overlap.</summary>
    /// <param name="local">The local date and time to minute or second precision.</param>
    /// <param name="zoneId">The system time-zone identifier for the location.</param>
    public static ZonedMoment Resolve(string local, string zoneId)
    {
        ArgumentNullException.ThrowIfNull(local);
        var zone = FindZone(zoneId);
        if (DateTime.TryParseExact(local, _localFormats, CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var clock))
        {
            if (zone.IsInvalidTime(clock))
            {
                throw new FormatException($"The local time {local} does not exist in {zone.Id}.");
            }

            if (zone.IsAmbiguousTime(clock))
            {
                throw new FormatException($"The local time {local} occurs twice in {zone.Id}. Include its UTC offset.");
            }

            try
            {
                return new ZonedMoment(new DateTimeOffset(clock, zone.GetUtcOffset(clock)), zone);
            }
            catch (ArgumentOutOfRangeException ex)
            {
                throw new FormatException("The resolved instant lies outside the supported date range.", ex);
            }
        }

        string qualified = local.EndsWith(UTC_SUFFIX) ? local[..^1] + ZERO_OFFSET : local;
        if (!DateTimeOffset.TryParseExact(qualified, _offsetFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var value))
        {
            throw new FormatException("Supply yyyy-MM-ddTHH:mm or yyyy-MM-ddTHH:mm:ss, optionally with ±HH:mm.");
        }

        if (zone.GetUtcOffset(value) != value.Offset)
        {
            throw new FormatException($"The supplied offset does not match the zone {zone.Id} at that instant.");
        }

        return new ZonedMoment(value, zone);
    }

    /// <summary>Expresses this same instant in another named zone.</summary>
    /// <param name="zoneId">The destination zone.</param>
    public ZonedMoment InZone(string zoneId)
    {
        var zone = FindZone(zoneId);
        try
        {
            return new ZonedMoment(Value.ToOffset(zone.GetUtcOffset(Value)), zone);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new FormatException("The destination time lies outside the supported date range.", ex);
        }
    }

    private static TimeZoneInfo FindZone(string zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId) || !TimeZoneInfo.TryFindSystemTimeZoneById(zoneId, out var zone))
        {
            throw new FormatException($"Unknown time zone '{zoneId}'. Supply an IANA zone such as Europe/Berlin.");
        }

        return zone;
    }

    /// <summary>Gets the local timestamp and its resolved offset.</summary>
    public DateTimeOffset Value { get; }
    /// <summary>Gets the time-zone rules used for the resolution.</summary>
    public TimeZoneInfo Zone { get; }
    /// <summary>Gets the local time, offset and zone in an invariant display format.</summary>
    public string Label => FormattableString.Invariant($"{Value:yyyy-MM-dd HH:mm:ss zzz} · {Zone.Id}");
    /// <summary>Gets the UTC timestamp of the instant.</summary>
    public string UtcLabel => Value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private const char UTC_SUFFIX = 'Z';
    private const string ZERO_OFFSET = "+00:00";
    private static readonly string[] _localFormats = ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"];
    private static readonly string[] _offsetFormats = [.. _localFormats.Select(format => format + "zzz")];
}
