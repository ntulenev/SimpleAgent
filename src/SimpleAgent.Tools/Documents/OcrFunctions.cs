using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Describes the OCR function and validates its arguments before local recognition.</summary>
internal static class OcrFunctions
{
    internal static ToolExecution Execute(FunctionCall call, OcrSource? source, IOcrReader? reader,
        AttachmentAllowance allowance, CancellationToken token)
    {
        if (source is null || reader is null)
        {
            return ToolExecution.Failed(call, "OCR requires a local scan or image attachment.");
        }

        try
        {
            using var document = ToolArguments.Parse(call.Arguments);
            var args = document.RootElement;
            int page = args.GetProperty(PAGE_KEY).GetInt32();
            var crop = args.GetProperty(REGION_KEY);
            var region = crop.ValueKind == JsonValueKind.Null ? null : new OcrRegion(
                crop.GetProperty(LEFT_KEY).GetInt32(), crop.GetProperty(TOP_KEY).GetInt32(),
                crop.GetProperty(WIDTH_KEY).GetInt32(), crop.GetProperty(HEIGHT_KEY).GetInt32());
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

    private const string HEIGHT_KEY = "height";
    private const string LEFT_KEY = "left";
    private const string PAGE_KEY = "page";
    private const string REGION_KEY = "region";
    private const string TOP_KEY = "top";
    private const string WIDTH_KEY = "width";
}
