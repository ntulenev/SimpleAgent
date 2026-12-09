using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Describes the OCR function and validates its arguments before local recognition.</summary>
internal static class OcrFunctions
{
    internal static object Definition(OcrSource source)
    {
        var integer = new { type = "integer" };
        var region = new
        {
            type = new[] { "object", "null" },
            properties = new { left = integer, top = integer, width = integer, height = integer },
            required = new[] { "left", "top", "width", "height" },
            additionalProperties = false
        };
        return Toolbox.Function(ToolNames.OCR_READ,
            $"Read printed English text locally. Select one physical page (1 to {source.PageCount}). " +
            "Use region=null for the full page or image. To crop, supply left, top, width and height in integer " +
            "percentages from the top left. Returns recognized text lines. Two reads per task.",
            new { page = integer, region }, ["page", "region"]);
    }

    internal static ToolExecution Execute(FunctionCall call, OcrSource? source, IOcrReader? reader,
        AttachmentAllowance allowance, CancellationToken token)
    {
        if (source is null || reader is null)
        {
            return ToolExecution.Failed(call, "OCR requires a local scan or image attachment.");
        }

        try
        {
            using var document = JsonDocument.Parse(call.Arguments);
            var args = document.RootElement;
            int page = args.GetProperty("page").GetInt32();
            var crop = args.GetProperty("region");
            var region = crop.ValueKind == JsonValueKind.Null ? null : new OcrRegion(
                crop.GetProperty("left").GetInt32(), crop.GetProperty("top").GetInt32(),
                crop.GetProperty("width").GetInt32(), crop.GetProperty("height").GetInt32());
            if (page < 1 || page > source.PageCount)
            {
                throw new FormatException($"Choose a physical page from 1 to {source.PageCount}.");
            }

            if (!allowance.TryReadOcr())
            {
                return ToolExecution.Failed(call, "Both OCR attempts for this task have been used.");
            }

            return ToolExecution.FromOcr(call, reader.Read(source, page, region, token));
        }
        catch (Exception ex) when (ex is FormatException or JsonException or KeyNotFoundException
            or InvalidOperationException or InvalidDataException or IOException or NotSupportedException)
        {
            return ToolExecution.Failed(call, ex.Message);
        }
    }
}
