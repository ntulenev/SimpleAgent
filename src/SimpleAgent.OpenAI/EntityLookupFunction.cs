using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Entities;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Maps the two entity lookup operations to bounded Wikidata reads.</summary>
internal static class EntityLookupFunction
{
    internal static object Definition() => Toolbox.Function(ToolNames.ENTITY_LOOKUP,
        "Look up public facts about named entities on Wikidata. First supply a name (add year or type to " +
        "disambiguate) and property=search. Then use a candidate Q-ID and one property. Follow returned IDs for " +
        "additional links. Award statements include the year when recorded.",
        new { entity = new { type = "string" }, property = new { type = "string",
            @enum = EntityProperty.Names.Prepend(SEARCH).ToArray() } }, ["entity", "property"]);

    internal static async Task<ToolExecution> ExecuteAsync(FunctionCall call, IEntityReader? reader,
        AttachmentAllowance allowance, CancellationToken token)
    {
        if (reader is null || !allowance.WebDocumentsEnabled)
        {
            return ToolExecution.Failed(call, "Wikidata access is disabled.");
        }

        try
        {
            using var json = JsonDocument.Parse(call.Arguments);
            string entity = json.RootElement.Required("entity");
            string property = json.RootElement.Required("property");
            if (!allowance.TryLookupEntity())
            {
                return ToolExecution.Failed(call, "The task's entity lookup limit has been reached.");
            }

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(_deadline);
            var result = property == SEARCH ? await reader.SearchAsync(entity, deadline.Token) :
                await reader.FollowAsync(new EntityId(entity), EntityProperty.Parse(property), deadline.Token);
            return ToolExecution.FromEntity(call, result);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return ToolExecution.Failed(call, "Wikidata lookup timed out.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or FormatException
            or JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException)
        {
            return ToolExecution.Failed(call, ex.Message);
        }
    }

    private const string SEARCH = "search";
    private static readonly TimeSpan _deadline = TimeSpan.FromSeconds(15);
}
