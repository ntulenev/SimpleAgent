using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Maps the interactive page function to a task-local browser session.</summary>
internal static class InteractiveFunctions
{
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
            PageAction.ValidateBatchSize(steps.GetArrayLength());

            var actions = steps.EnumerateArray().Select(step => new PageAction(step.Required("kind"),
                step.Required("label"), step.GetProperty("value").GetString()!)).ToArray();
            string find = args.GetProperty("find").GetString() ?? throw new FormatException("Expected a text filter.");
            return ToolExecution.FromPage(call, await session.ReadAsync(url, actions, find, token));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or TimeoutException
            or FormatException or JsonException or ArgumentException or InvalidOperationException
                or NotSupportedException
            or KeyNotFoundException)
        {
            return ToolExecution.Failed(call, ex.Message);
        }
    }
}
