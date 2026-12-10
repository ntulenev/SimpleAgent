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

    internal static object PathDefinition() => Toolbox.Function(ToolNames.ENTITY_PATH,
        "Read a property of the entities connected to a starting item, with citations and statement years. " +
        "For a comparison of someone and their relative, use a single path from the named person and set " +
        "include_root=true. The tool discovers all matching relatives within its branch limit.",
        new
        {
            entity = new { type = "string", description = "Starting Wikidata item Q-ID." },
            via = new { type = "string", @enum = EntityProperty.Names.ToArray(),
                description = "Who or what connects the root to the subjects of the question? Use child for a " +
                    "daughter or son, director for the filmmaker of a film." },
            property = new { type = "string", @enum = EntityProperty.Names.ToArray(),
                description = "The fact to read on each connected item, e.g. award_received for prizes." },
            include_root = new { type = "boolean",
                description = "True to read that same fact on the root too, for comparison. Otherwise false." }
        }, ["entity", "via", "property", "include_root"]);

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
            if (!allowance.TryLookupEntity())
            {
                return ToolExecution.Failed(call, "The task's entity lookup limit has been reached.");
            }

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(_deadline);
            if (call.Name == ToolNames.ENTITY_PATH)
            {
                var path = await FollowPathAsync(reader, new EntityId(entity), json.RootElement, allowance,
                    deadline.Token, token);
                return ToolExecution.FromEntityPath(call, path);
            }

            string property = json.RootElement.Required("property");
            var result = property == SEARCH ? await reader.SearchAsync(entity, deadline.Token) :
                await reader.FollowAsync(new EntityId(entity), EntityProperty.Parse(property), deadline.Token);
            return ToolExecution.FromEntity(call, result);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return ToolExecution.Failed(call, "Wikidata lookup timed out.");
        }
        catch (Exception ex) when (IsReadError(ex))
        {
            return ToolExecution.Failed(call, ex.Message);
        }
    }

    private static async Task<EntityPathResult> FollowPathAsync(IEntityReader reader, EntityId root, JsonElement args,
        AttachmentAllowance allowance, CancellationToken deadline, CancellationToken cancellation)
    {
        var first = EntityProperty.Parse(args.Required("via"));
        var second = EntityProperty.Parse(args.Required("property"));
        bool includeRoot = args.GetProperty("include_root").GetBoolean();
        var start = await reader.FollowAsync(root, first, deadline);
        (EntityLookupResult? Read, string? Error)? comparison = null;
        if (includeRoot)
        {
            comparison = first == second ? (start, null) : await ReadBranchAsync(root);
        }

        Dictionary<EntityId, (EntityLookupResult? Read, string? Error)> branches = [];
        foreach (var target in start.Destinations)
        {
            cancellation.ThrowIfCancellationRequested();
            if (branches.Count >= EntityPathResult.MAX_BRANCHES)
            {
                branches.Add(target.Id, (null, "Path branch limit reached."));
            }
            else
            {
                branches.Add(target.Id, await ReadBranchAsync(target.Id));
            }
        }

        cancellation.ThrowIfCancellationRequested();
        return new EntityPathResult(start, second, branches, comparison);

        async Task<(EntityLookupResult? Read, string? Error)> ReadBranchAsync(EntityId id)
        {
            cancellation.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested)
            {
                return (null, "Path deadline reached.");
            }

            if (!allowance.TryLookupEntity())
            {
                return (null, "Task lookup limit reached.");
            }

            try
            {
                return (await reader.FollowAsync(id, second, deadline), null);
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                return (null, "Wikidata lookup timed out.");
            }
            catch (Exception ex) when (IsReadError(ex))
            {
                return (null, ex.Message);
            }
        }
    }

    private static bool IsReadError(Exception error) => error is HttpRequestException or IOException or
        InvalidDataException or FormatException or JsonException or KeyNotFoundException or InvalidOperationException or
        ArgumentException;

    private const string SEARCH = "search";
    private static readonly TimeSpan _deadline = TimeSpan.FromSeconds(15);
}
