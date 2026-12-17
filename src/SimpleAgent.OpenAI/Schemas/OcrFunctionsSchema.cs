using Microsoft.Extensions.AI;
using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Describes the OcrFunctions arguments accepted by the provider.</summary>
internal static class OcrFunctionsSchema
{
    internal static AIFunctionDeclaration Definition(OcrSource source)
    {
        var integer = new { type = "integer" };
        var region = ToolSchemaMapper.StrictObject(
            new { left = integer, top = integer, width = integer, height = integer }, nullable: true);
        return ToolSchemaMapper.Function(ToolNames.OCR_READ,
            $"Read printed English text locally. Select one physical page (1 to {source.PageCount}). " +
            "Use region=null for the full page or image. To crop, supply left, top, width and height in integer " +
            "percentages from the top left. Returns recognized text lines. Two reads per task.",
            new { page = integer, region });
    }
}
