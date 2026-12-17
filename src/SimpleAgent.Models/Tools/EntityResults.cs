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

/// <summary>Validates calls and creates entity tool receipts.</summary>
internal static class EntityResults
{
    internal static ToolExecution FromEntity(FunctionCall call, EntityLookupResult lookup)
    {
        ToolExecution.RequireTool(call, ToolNames.ENTITY_LOOKUP);
        ArgumentNullException.ThrowIfNull(lookup);
        return new(call, lookup.Output) { EntityData = new(null, lookup, null) };
    }

    internal static ToolExecution FromEntityPath(FunctionCall call, EntityPathResult path)
    {
        ToolExecution.RequireTool(call, ToolNames.ENTITY_PATH);
        ArgumentNullException.ThrowIfNull(path);
        return new(call, path.Output) { EntityData = new(null, null, path) };
    }

    internal static ToolExecution FromResolution(FunctionCall call, EntityResolution resolution, ToolExecution? read)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(resolution);
        if (call.Name is not (ToolNames.ENTITY_LOOKUP or ToolNames.ENTITY_PATH) ||
            (resolution.Selected is null) != (read is null) || (read is not null && read.Call != call))
        {
            throw new ArgumentException("Expected a name decision for the originating Wikidata call.");
        }

        string output = read is null ? resolution.Output : $"{resolution.Output}\n{read.Output}";
        return new(call, output, read?.Error)
        {
            EntityData = new(resolution, read?.Entity, read?.EntityPath)
        };
    }
}
