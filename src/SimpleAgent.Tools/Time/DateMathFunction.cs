using System.Text.Json;
using SimpleAgent.Models.Time;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Maps the date_math contract to named-zone calculations.</summary>
internal static class DateMathFunction
{
    internal static ToolExecution Execute(FunctionCall call, JsonElement args)
    {
        var start = ZonedMoment.Resolve(args.Required(JsonFields.START), args.Required(JsonFields.START_ZONE));
        string endZone = args.Required(JsonFields.END_ZONE);
        string? end = args.GetProperty(END_KEY).GetString();
        var result = args.Required(JsonFields.OPERATION) switch
        {
            CONVERT when end is null => TimeCalculation.Convert(start, endZone),
            ELAPSED when end is not null => TimeCalculation.Between(start, ZonedMoment.Resolve(end, endZone)),
            _ => throw new FormatException("Use convert with end=null or elapsed with both local timestamps.")
        };
        return ToolExecution.FromTime(call, result);
    }

    private const string CONVERT = "convert";
    private const string ELAPSED = "elapsed";

    private const string END_KEY = "end";
}
