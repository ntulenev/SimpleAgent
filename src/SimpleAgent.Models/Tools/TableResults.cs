using System.Collections.Immutable;
using System.Globalization;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Entities;
using SimpleAgent.Models.Measurements;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Time;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Models.Tools;

/// <summary>Validates calls and creates table tool receipts.</summary>
internal static class TableResults
{
    internal static ToolExecution FromTable(FunctionCall call, string output, string summary)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        if (call.Name is not (ToolNames.TABLE_LIST or ToolNames.TABLE_READ or
            ToolNames.TABLE_QUERY or ToolNames.TABLE_JOIN))
        {
            throw new ArgumentException("Table results must belong to a table tool.", nameof(call));
        }

        return new(call, output) { TableSummary = summary };
    }

    internal static ToolExecution FromComparison(FunctionCall call, string output, string summary,
        TableComparison comparison)
    {
        ToolExecution.RequireTool(call, ToolNames.TABLE_COMPARE);
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        ArgumentNullException.ThrowIfNull(comparison);
        return new(call, output) { TableSummary = summary, Comparison = comparison };
    }

    internal static ToolExecution FromJsonList(FunctionCall call, string output, JsonRecordIndex index)
    {
        ToolExecution.RequireTool(call, ToolNames.JSON_LIST);
        ArgumentNullException.ThrowIfNull(index);
        return new(call, output) { ListedArrays = index };
    }

    internal static ToolExecution FromQuery(FunctionCall call, string output, WorksheetQuery query,
        WorksheetQueryResult result)
    {
        ToolExecution.RequireTool(call, ToolNames.DATA_QUERY);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(result);
        return new(call, output) { QueryData = new(query, result) };
    }
}
