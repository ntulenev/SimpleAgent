using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Maps the interactive page function to a task-local browser session.</summary>
internal static class InteractiveFunctions
{
    internal static object Definition()
    {
        var label = new { type = "string" };
        var item = new
        {
            type = "object",
            properties = new { kind = new { type = "string", @enum = new[] { PageAction.CLICK, PageAction.SELECT } },
                label, value = label },
            additionalProperties = false,
            required = new[] { "kind", "label", "value" }
        };
        return Toolbox.Function(ToolNames.INTERACT_WEB_PAGE,
            "Inspect a public HTTPS page, including JavaScript results. Use actions=[] to discover controls and " +
            "their options. Select by accessible label and option text, or click a button/tab with value=''. " +
            "Page state persists. Three total action attempts per page. find filters visible rows, links and text. " +
            "Use find='' for an overview. Pass a revealed workbook URL to open_document.",
            new { url = label, actions = new { type = "array", items = item, maxItems = PageAction.LIMIT }, find = label },
            ["url", "actions", "find"]);
    }

    internal static async Task<ToolExecution> ExecuteAsync(FunctionCall call, IInteractiveWebSession? session,
        CancellationToken token)
    {
        if (session is null)
        {
            return ToolExecution.Failed(call, "Interactive browsing is unavailable for this task.");
        }

        try
        {
            using var document = JsonDocument.Parse(call.Arguments);
            var args = document.RootElement;
            if (!Uri.TryCreate(args.Required("url"), UriKind.Absolute, out var url))
            {
                throw new FormatException("Expected an absolute HTTPS page URL.");
            }

            var steps = args.GetProperty("actions");
            if (steps.GetArrayLength() > PageAction.LIMIT)
            {
                throw new FormatException("Choose at most three actions on a page.");
            }

            var actions = steps.EnumerateArray().Select(step => new PageAction(step.Required("kind"),
                step.Required("label"), step.GetProperty("value").GetString()!)).ToArray();
            string find = args.GetProperty("find").GetString() ?? throw new FormatException("Expected a text filter.");
            return ToolExecution.FromPage(call, await session.ReadAsync(url, actions, find, token));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or TimeoutException
            or FormatException or JsonException or ArgumentException or InvalidOperationException or NotSupportedException
            or KeyNotFoundException)
        {
            return ToolExecution.Failed(call, ex.Message);
        }
    }
}
