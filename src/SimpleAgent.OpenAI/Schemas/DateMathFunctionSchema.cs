using Microsoft.Extensions.AI;
using System.Text.Json;
using SimpleAgent.Models.Time;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Describes the DateMathFunction arguments accepted by the provider.</summary>
internal static class DateMathFunctionSchema
{
    internal static AIFunctionDeclaration Definition()
    {
        var text = new { type = "string" };
        return ToolSchemaMapper.Function(ToolNames.DATE_MATH,
            "Convert a local date and time to another zone, or measure actual elapsed time with DST rules. " +
            "Use yyyy-MM-ddTHH:mm[:ss] timestamps and IANA start_zone and end_zone. For convert, end is null " +
            "and end_zone is the destination. For elapsed supply both timestamps. For a repeated local time " +
            "include an explicit ±HH:mm offset only if it is known.",
            new
            {
                operation = new { type = "string", @enum = new[] { CONVERT, ELAPSED } },
                start = text,
                start_zone = text,
                end = new { type = new[] { "string", "null" } },
                end_zone = text
            },
            ["operation", "start", "start_zone", "end", "end_zone"]);
    }

    private const string CONVERT = "convert";
    private const string ELAPSED = "elapsed";
}
