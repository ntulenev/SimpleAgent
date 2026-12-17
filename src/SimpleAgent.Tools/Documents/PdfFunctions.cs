using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Exposes bounded PDF search and page excerpts as strict Responses functions.</summary>
internal static class PdfFunctions
{
    internal static ToolExecution Execute(FunctionCall call, JsonElement args, PdfTextDocument pdf)
    {
        return call.Name == ToolNames.PDF_SEARCH
            ? ToolExecution.FromPdf(call, pdf.Search(args.Required(JsonFields.QUERY)))
            : ToolExecution.FromPage(call, pdf, args.GetProperty(PAGE_KEY).GetInt32(),
                args.GetProperty(OFFSET_KEY).GetInt32());
    }

    private const string OFFSET_KEY = "offset";
    private const string PAGE_KEY = "page";
}
