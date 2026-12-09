using System.Text.Json;
using SimpleAgent.Models.Time;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Maps the date_math contract to named-zone calculations.</summary>
internal static class DateMathFunction
{
    internal static object Definition()
    {
        var text = new { type = "string" };
        return Toolbox.Function(ToolNames.DATE_MATH,
            "Convert a local date and time to another zone, or measure actual elapsed time with DST rules. " +
            "Use yyyy-MM-ddTHH:mm[:ss] timestamps and IANA start_zone and end_zone. For convert, end is null " +
            "and end_zone is the destination. For elapsed supply both timestamps. For a repeated local time " +
            "include an explicit ±HH:mm offset only if it is known.",
            new { operation = new { type = "string", @enum = new[] { CONVERT, ELAPSED } }, start = text,
                start_zone = text, end = new { type = new[] { "string", "null" } }, end_zone = text },
            ["operation", "start", "start_zone", "end", "end_zone"]);
    }

    internal static ToolExecution Execute(FunctionCall call, JsonElement args)
    {
        var start = ZonedMoment.Resolve(args.Required("start"), args.Required("start_zone"));
        string endZone = args.Required("end_zone");
        string? end = args.GetProperty("end").GetString();
        var result = args.Required("operation") switch
        {
            CONVERT when end is null => TimeCalculation.Convert(start, endZone),
            ELAPSED when end is not null => TimeCalculation.Between(start, ZonedMoment.Resolve(end, endZone)),
            _ => throw new FormatException("Use convert with end=null or elapsed with both local timestamps.")
        };
        return ToolExecution.FromTime(call, result);
    }

    private const string CONVERT = "convert";
    private const string ELAPSED = "elapsed";
}
