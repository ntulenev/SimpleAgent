using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace ResearchMcp.Geography;

/// <summary>Calculates distances from coordinates gathered during a research task.</summary>
[McpServerToolType]
internal static class GeographyTools
{
    /// <summary>Calculates the shortest distance along a spherical model of the Earth's surface.</summary>
    /// <param name="startLatitude">The starting latitude in decimal degrees.</param>
    /// <param name="startLongitude">The starting longitude in decimal degrees.</param>
    /// <param name="endLatitude">The destination latitude in decimal degrees.</param>
    /// <param name="endLongitude">The destination longitude in decimal degrees.</param>
    [McpServerTool(Name = "geo_distance", ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Calculate an approximate great-circle distance in kilometers between two known coordinates. " +
        "Use decimal degrees. This measures the shortest path on a spherical Earth.")]
    public static DistanceResult Distance(
        [Description("Starting latitude in decimal degrees, from -90 to 90.")] double startLatitude,
        [Description("Starting longitude in decimal degrees, from -180 to 180.")] double startLongitude,
        [Description("Destination latitude in decimal degrees, from -90 to 90.")] double endLatitude,
        [Description("Destination longitude in decimal degrees, from -180 to 180.")] double endLongitude)
    {
        ValidateCoordinate(startLatitude, MAX_LATITUDE, nameof(startLatitude));
        ValidateCoordinate(startLongitude, MAX_LONGITUDE, nameof(startLongitude));
        ValidateCoordinate(endLatitude, MAX_LATITUDE, nameof(endLatitude));
        ValidateCoordinate(endLongitude, MAX_LONGITUDE, nameof(endLongitude));

        double start = double.DegreesToRadians(startLatitude);
        double end = double.DegreesToRadians(endLatitude);
        double longitudeDifference = Math.IEEERemainder(endLongitude - startLongitude, FULL_TURN_DEGREES);
        double longitude = double.DegreesToRadians(longitudeDifference);

        double haversine = Haversine(end - start)
            + Math.Cos(start) * Math.Cos(end) * Haversine(longitude);
        double centralAngle = HALF_ANGLE_DIVISOR * Math.Asin(Math.Sqrt(Math.Clamp(haversine, 0, 1)));
        return new DistanceResult(MEAN_EARTH_RADIUS_KILOMETERS * centralAngle);
    }

    private static double Haversine(double radians)
    {
        double sineOfHalfAngle = Math.Sin(radians / HALF_ANGLE_DIVISOR);
        return sineOfHalfAngle * sineOfHalfAngle;
    }

    private static void ValidateCoordinate(double value, double maximum, string name)
    {
        if (!double.IsFinite(value) || Math.Abs(value) > maximum)
        {
            throw new McpException($"{name} must be between {-maximum} and {maximum} decimal degrees.");
        }
    }

    /// <summary>Reports the distance along the great circle through the two positions.</summary>
    /// <param name="Kilometers">The approximate surface distance in kilometers.</param>
    public sealed record DistanceResult(double Kilometers);

    private const double MAX_LATITUDE = 90;
    private const double MAX_LONGITUDE = 180;
    private const double FULL_TURN_DEGREES = 360;
    private const double HALF_ANGLE_DIVISOR = 2;
    private const double MEAN_EARTH_RADIUS_KILOMETERS = 6371.0088;
}
