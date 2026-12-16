using Microsoft.Extensions.AI;
using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Describes the DataQueryFunction arguments accepted by the provider.</summary>
internal static class DataQueryFunctionSchema
{
    internal static AIFunctionDeclaration Definition(DocumentHandle[] handles, DocumentCatalog? catalog)
    {
        var attached = handles.Where(handle => handle.IsAttachment)
            .Select(handle => $"{handle.Value} = {catalog!.ResolveFile(handle).Name}").ToArray();
        string files = attached.Length == 0 ? string.Empty : " For cross-file analysis, pass each attachment " +
            $"as a separate source in the same query. Attached tables: {string.Join(", ", attached)}.";
        var source = new
        {
            type = "object",
            properties = new
            {
                document = new { type = "string", @enum = handles.Select(handle => handle.Value) },
                sheet = new { type = "string" },
                range = new { type = new[] { "string", "null" } }
            },
            required = new[] { "document", "sheet", "range" },
            additionalProperties = false
        };
        return ToolSchemaMapper.Function(ToolNames.DATA_QUERY,
            "Run one read-only SQLite SELECT, including WITH and window functions, over opened worksheets. " +
            "Pass sources in order as t1, t2, t3. Null range uses the whole sheet. First row supplies column " +
            "names. All input values are TEXT; blanks are NULL. CAST numbers for numeric comparisons. " +
            "Use sheet names and headers already supplied. For missing details use table_list or json_list. " +
            "For JSON use the exact path as sheet. Use table_read for sample values. At most 25 result rows." + files,
            new
            {
                sources = new { type = "array", items = source, minItems = 1, maxItems = WorksheetQuery.MAX_SOURCES },
                sql = new { type = "string" }
            }, ["sources", "sql"]);
    }
}
