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

/// <summary>Validates calls and creates measurement tool receipts.</summary>
internal static class MeasurementResults
{
    internal static ToolExecution FromTime(FunctionCall call, TimeCalculation result)
    {
        ToolExecution.RequireTool(call, ToolNames.DATE_MATH);
        ArgumentNullException.ThrowIfNull(result);
        string output = string.Join("\n", result.Evidence.Select(row => $"{row.Label}: {row.Value}"));
        return new(call, output) { Time = result };
    }

    internal static ToolExecution FromCalculation(FunctionCall call, Calculation value)
    {
        ToolExecution.RequireTool(call, ToolNames.CALCULATOR);
        ArgumentNullException.ThrowIfNull(value);
        return new(call, value.Value.ToString(CultureInfo.InvariantCulture)) { Calculation = value };
    }

    internal static ToolExecution FromConversion(FunctionCall call, UnitConversion result)
    {
        ToolExecution.RequireTool(call, ToolNames.UNIT_CONVERT);
        ArgumentNullException.ThrowIfNull(result);
        string output = string.Join("\n", result.Rules.Append(result.Equation));
        return new(call, output) { Conversion = result };
    }
}
