using Microsoft.Extensions.AI;
using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Describes the TableComparisonFunction arguments accepted by the provider.</summary>
internal static class TableComparisonFunctionSchema
{
    internal static AIFunctionDeclaration Definition(DocumentHandle[] handles)
    {
        var text = new { type = "string" };
        var source = new
        {
            type = "object",
            properties = new
            {
                document = new { type = "string", @enum = handles.Select(handle => handle.Value) },
                sheet = text,
                range = new { type = new[] { "string", "null" } },
                key_column = text,
                value_column = text
            },
            required = new[] { "document", "sheet", "range", "key_column", "value_column" },
            additionalProperties = false
        };
        return ToolSchemaMapper.Function(ToolNames.TABLE_COMPARE,
            "Match unique text keys across two table ranges. Left is the baseline, right is the later value. " +
            "Use exact sheet and column names. A null range uses the whole sheet with headers in row 1. " +
            "Set percentage for 100 * (right - left) / left, otherwise get right - left. " +
            "Unmatched keys and undefined rates are excluded. Descending ranks largest signed changes first.",
            new
            {
                left = source,
                right = source,
                percentage = new { type = "boolean" },
                descending = new { type = "boolean" },
                limit = new { type = "integer", minimum = 1, maximum = TableComparison.MAX_RESULTS }
            }, ["left", "right", "percentage", "descending", "limit"]);
    }
}
