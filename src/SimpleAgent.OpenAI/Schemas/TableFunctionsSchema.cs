using System.Text.Json;
using Microsoft.Extensions.AI;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Describes the TableFunctions arguments accepted by the provider.</summary>
internal static class TableFunctionsSchema
{
    internal static AIFunctionDeclaration Definition(string name, DocumentHandle[]? handles = null) =>
        name switch
        {
            ToolNames.TABLE_LIST => ToolSchemaMapper.Function(name,
                "List worksheet bounds as an A1 range, dimensions and first-row headers. " +
                "CSV has one sheet named CSV. Use the listed endpoints when choosing cells. " +
                "A table_read can return up to 200 cells. " +
                "If fewer headers than columns are shown, use table_read for the remaining cells.",
                new { }, handles),
            ToolNames.TABLE_READ => ToolSchemaMapper.Function(name,
                "Read an A1 rectangle of up to 200 cells. Set bottom_right=true when the task asks for the last " +
                "cell of the last row. The reader checks the actual sheet bounds and reports the value.",
                new { sheet = _text, range = _text, bottom_right = new { type = "boolean" } }, handles),
            ToolNames.TABLE_QUERY => ToolSchemaMapper.Function(name,
                "Aggregate a header-based rectangle. Null range selects the whole sheet. Use exact column headers. " +
                "Filters combine with AND. Use null group_by for one total and null value_column for count. " +
                "For verbatim spreadsheet evidence, read the original cells with table_read.",
                new
                {
                    sheet = _text,
                    range = _optionalText,
                    filters = new { type = "array", items = _filterSchema },
                    operation = new { type = "string", @enum = TableQuery.OperationNames },
                    value_column = _optionalText,
                    group_by = _optionalText
                }, handles),
            _ => throw new InvalidOperationException("Unknown table function.")
        };

    internal static object FilterSchema => _filterSchema;
    private static readonly object _text = new { type = "string" };
    private static readonly object _optionalText = new { type = new[] { "string", "null" } };
    private static readonly object _filterSchema = ToolSchemaMapper.StrictObject(new
    {
        column = _text,
        op = new { type = "string", @enum = TableFilter.OperatorNames },
        value = _text
    });
}
