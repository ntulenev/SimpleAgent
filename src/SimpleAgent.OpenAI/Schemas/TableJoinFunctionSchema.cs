using Microsoft.Extensions.AI;
using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Describes the TableJoinFunction arguments accepted by the provider.</summary>
internal static class TableJoinFunctionSchema
{
    internal static AIFunctionDeclaration Definition(DocumentHandle[] handles)
    {
        var text = new { type = "string" };
        var optionalText = new { type = new[] { "string", "null" } };
        var source = new
        {
            type = "object",
            properties = new
            {
                document = new { type = "string", @enum = handles.Select(handle => handle.Value) },
                sheet = text,
                range = optionalText,
                key_column = text,
                columns = new { type = "array", items = text, maxItems = JoinSource.MAX_COLUMNS }
            },
            required = new[] { "document", "sheet", "range", "key_column", "columns" },
            additionalProperties = false
        };
        var query = new
        {
            type = new[] { "object", "null" },
            properties = new
            {
                filters = new { type = "array", items = TableFunctionsSchema.FilterSchema },
                operation = new { type = "string", @enum = TableQuery.OperationNames },
                value_column = optionalText,
                group_by = optionalText
            },
            required = new[] { "filters", "operation", "value_column", "group_by" },
            additionalProperties = false
        };
        return ToolSchemaMapper.Function(ToolNames.TABLE_JOIN,
            "Inner join two ranges by a trimmed case-sensitive key. Put the unique lookup on the right. " +
            "Select columns from each source using original headers. A null range uses the whole sheet. " +
            "In query use key, left.Header or right.Header for projected columns. Filter and aggregate all matches " +
            "as with table_query. A null query previews the first ten matched rows.",
            new { left = source, right = source, query }, ["left", "right", "query"]);
    }
}
