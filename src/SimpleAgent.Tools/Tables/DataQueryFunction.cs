using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Exposes read-only worksheet SQL through the model's strict function contract.</summary>
internal static class DataQueryFunction
{
    internal static ToolExecution Execute(FunctionCall call, JsonElement args, Attachment? local,
        DocumentCatalog? catalog, IWorksheetQueryReader reader, CancellationToken token)
    {
        var sources = args.GetProperty(SOURCES_KEY).EnumerateArray().Select(source =>
        {
            var (sheet, range, label) = TableFunctions.ReadSource(source, local, catalog, includeFileName: true);
            return new QuerySource(sheet, range, label);
        });
        var query = new WorksheetQuery(args.Required(JsonFields.SQL), sources);
        var result = reader.Execute(query, token);
        string output = TableFunctions.SerializeResult(new
        {
            columns = result.Columns,
            rows = result.Rows,
            truncated = result.Truncated
        });
        return ToolExecution.FromQuery(call, output, query, result);
    }

    private const string SOURCES_KEY = "sources";
}
