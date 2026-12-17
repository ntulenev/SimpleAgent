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
            using var document = ToolArguments.Parse(call.Arguments);
            var args = document.RootElement;
            if (!Uri.TryCreate(args.Required(JsonFields.URL), UriKind.Absolute, out var url))
            {
                throw new FormatException("Expected an absolute HTTPS page URL.");
            }

            var steps = args.GetProperty(ACTIONS_KEY);
            PageAction.ValidateBatchSize(steps.GetArrayLength());

            var actions = steps.EnumerateArray().Select(step => new PageAction(step.Required(JsonFields.KIND),
                step.Required(JsonFields.LABEL), step.GetProperty(VALUE_KEY).GetString()!)).ToArray();
            string find = args.GetProperty(FIND_KEY).GetString() ?? throw new FormatException(
                "Expected a text filter.");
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

    private const string ACTIONS_KEY = "actions";
    private const string FIND_KEY = "find";
    private const string VALUE_KEY = "value";
}
