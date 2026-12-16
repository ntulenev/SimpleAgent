using Microsoft.Extensions.AI;
using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Entities;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Describes the EntityLookupFunction arguments accepted by the provider.</summary>
internal static class EntityLookupFunctionSchema
{
    internal static AIFunctionDeclaration Definition() => ToolSchemaMapper.Function(ToolNames.ENTITY_LOOKUP,
        "Read a Wikidata property by Q-ID or by name. Include the type and year supplied in the question. " +
        "A unique match is read in the same call. Ambiguous names return choices. Use property=search to " +
        "list candidates explicitly. Award statements include the year when recorded.",
        new
        {
            entity = new { type = "string" },
            property = new
            {
                type = "string",
                @enum = EntityProperty.Names.Prepend(SEARCH).ToArray()
            }
        }, ["entity", "property"]);

    internal static AIFunctionDeclaration PathDefinition() => ToolSchemaMapper.Function(ToolNames.ENTITY_PATH,
        "Read a property of the entities connected to a starting item, with citations and statement years. " +
        "For a comparison of someone and their relative, use a single path from the named person and set " +
        "include_root=true. The tool discovers all matching relatives within its branch limit.",
        new
        {
            entity = new
            {
                type = "string",
                description = "Starting Q-ID or full name including any supplied " +
                "year and type. For a qualified title, submit the name directly."
            },
            via = new
            {
                type = "string",
                @enum = EntityProperty.Names.ToArray(),
                description = "Who or what connects the root to the subjects of the question? Use child for a " +
                    "daughter or son, director for the filmmaker of a film."
            },
            property = new
            {
                type = "string",
                @enum = EntityProperty.Names.ToArray(),
                description = "The fact to read on each connected item, e.g. award_received for prizes."
            },
            include_root = new
            {
                type = "boolean",
                description = "True to read that same fact on the root too, for comparison. Otherwise false."
            }
        }, ["entity", "via", "property", "include_root"]);

    private const string SEARCH = "search";
}
