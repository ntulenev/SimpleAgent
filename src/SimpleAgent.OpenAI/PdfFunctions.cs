using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Exposes bounded PDF search and page excerpts as strict Responses functions.</summary>
internal static class PdfFunctions
{
    internal static object Definition(string name, int pageCount) => name switch
    {
        ToolNames.PDF_SEARCH => Toolbox.Function(name,
            $"Search the {pageCount}-page PDF for a literal phrase and return short matches with page numbers.",
            new { query = new { type = "string" } }, ["query"]),
        ToolNames.PDF_READ_PAGE => Toolbox.Function(name,
            $"Read a passage on page 1 to {pageCount}. Start at offset 0. Continue with next_offset if needed.",
            new { page = new { type = "integer" }, offset = new { type = "integer" } }, ["page", "offset"]),
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    internal static ToolExecution Execute(FunctionCall call, JsonElement args, PdfTextDocument pdf)
    {
        string output = call.Name == ToolNames.PDF_SEARCH
            ? pdf.Search(args.Required("query"))
            : pdf.ReadPage(args.GetProperty("page").GetInt32(), args.GetProperty("offset").GetInt32());
        return ToolExecution.FromPdf(call, output);
    }
}
