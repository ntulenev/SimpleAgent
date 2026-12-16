using Microsoft.Extensions.AI;
using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Describes the InteractiveFunctions arguments accepted by the provider.</summary>
internal static class InteractiveFunctionsSchema
{
    internal static AIFunctionDeclaration Definition()
    {
        var label = new { type = "string" };
        var item = new
        {
            type = "object",
            properties = new
            {
                kind = new { type = "string", @enum = new[] { PageAction.CLICK, PageAction.SELECT } },
                label,
                value = label
            },
            additionalProperties = false,
            required = new[] { "kind", "label", "value" }
        };
        return ToolSchemaMapper.Function(ToolNames.INTERACT_WEB_PAGE,
            "Inspect a public HTTPS page, including JavaScript results. Use actions=[] to discover controls and " +
            "their options. Select by accessible label and option text, or click a button/tab with value=''. " +
            $"Page state persists. {PageAction.LIMIT} total action attempts per page. " +
            "find filters visible rows, links and text. " +
            "Use find='' for an overview. Pass a revealed workbook URL to open_document.",
            new
            {
                url = label,
                actions = new
                {
                    type = "array",
                    items = item,
                    maxItems = PageAction.LIMIT
                },
                find = label
            },
            ["url", "actions", "find"]);
    }
}
