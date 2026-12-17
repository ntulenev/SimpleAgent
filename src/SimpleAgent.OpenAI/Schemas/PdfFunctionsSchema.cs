using Microsoft.Extensions.AI;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.OpenAI;

/// <summary>Describes the PdfFunctions arguments accepted by the provider.</summary>
internal static class PdfFunctionsSchema
{
    internal static AIFunctionDeclaration Definition(string name, AgentTask task)
    {
        var handles = task.Documents?.HandlesFor(name, task.Attachment);
        var pdf = task.Attachment?.Pdf;
        string guide = string.Empty;
        if (task.Documents is { } catalog && handles is not null && handles.Any(handle => handle.IsAttachment))
        {
            guide = " Use document handles directly. Batch independent PDF reads in one turn. " +
                string.Join(", ", handles.Where(handle => handle.IsAttachment)
                    .Select(handle => Describe(handle, catalog.ResolveFile(handle))));
        }
        else if (pdf?.CurrentSignedPage is { } currentPage)
        {
            guide = $" The local PDF labels page {currentPage} current and signed." +
                " Read it directly for current records.";
        }

        return name switch
        {
            ToolNames.PDF_SEARCH => ToolSchemaMapper.Function(name,
                "Search the PDF for a literal phrase and return short matches with page numbers." + guide,
                new { query = new { type = "string" } }, handles),
            ToolNames.PDF_READ_PAGE => ToolSchemaMapper.Function(name,
                (handles is null ? $"Read a passage on page 1 to {pdf!.PageCount}."
                    : "Read a numbered physical page.") +
                " Start at offset 0. Continue with next_offset if needed." + guide,
                new { page = new { type = "integer" }, offset = new { type = "integer" } }, handles),
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
    }

    private static string Describe(DocumentHandle handle, Attachment attachment)
    {
        var pdf = attachment.Pdf!;
        string revision = pdf.CurrentSignedPage is { } page ? $", page {page} current and signed" : string.Empty;
        return $"{handle.Value} = {attachment.Name} ({pdf.PageCount} pages{revision})";
    }
}
