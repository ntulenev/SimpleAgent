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
        "Read a Wikidata property by Q-ID or by name. Include the type and year supplied in the question. " +
        "A unique match is read in the same call. Ambiguous names return choices. Use property=search to " +
        "list candidates explicitly. Award statements include the year when recorded.",
        new { entity = new { type = "string" }, property = new { type = "string",
            @enum = EntityProperty.Names.Prepend(SEARCH).ToArray() } }, ["entity", "property"]);

    internal static object PathDefinition() => Toolbox.Function(ToolNames.ENTITY_PATH,
        "Read a property of the entities connected to a starting item, with citations and statement years. " +
        "For a comparison of someone and their relative, use a single path from the named person and set " +
        "include_root=true. The tool discovers all matching relatives within its branch limit.",
        new
        {
            entity = new { type = "string", description = "Starting Q-ID or full name including any supplied " +
                "year and type. For a qualified title, submit the name directly." },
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

        EntityResolution? resolution = null;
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
            var args = json.RootElement;
            string property = args.Required("property");
            if (call.Name == ToolNames.ENTITY_LOOKUP && property == SEARCH)
            {
                return ToolExecution.FromEntity(call, await reader.SearchAsync(entity, deadline.Token));
            }

            var requested = EntityProperty.Parse(property);
            bool path = call.Name == ToolNames.ENTITY_PATH;
            var via = path ? EntityProperty.Parse(args.Required("via")) : null;
            bool compare = path && args.GetProperty("include_root").GetBoolean();
            EntityId id;
            if (EntityId.LooksLikeIdentifier(entity.Trim()))
            {
                id = new EntityId(entity.Trim());
            }
            else
            {
                var candidates = await reader.SearchAsync(EntityResolution.SearchName(entity), deadline.Token);
                resolution = EntityResolution.Match(entity, candidates);
                if (resolution.Selected is null)
                {
                    return ToolExecution.FromResolution(call, resolution, null);
                }

                id = resolution.Selected.Id;
                if (!allowance.TryLookupEntity())
                {
                    return Failure("The task's entity lookup limit has been reached.");
                }
            }

            var read = via is null
                ? ToolExecution.FromEntity(call, await reader.FollowAsync(id, requested, deadline.Token))
                : ToolExecution.FromEntityPath(call, await FollowPathAsync(reader, id, via, requested, compare,
                    allowance, deadline.Token, token));
            return resolution is null ? read : ToolExecution.FromResolution(call, resolution, read);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return Failure("Wikidata lookup timed out.");
        }
        catch (Exception ex) when (IsReadError(ex))
        {
            return Failure(ex.Message);
        }

        ToolExecution Failure(string message)
        {
            var failure = ToolExecution.Failed(call, message);
            return resolution?.Selected is null ? failure : ToolExecution.FromResolution(call, resolution, failure);
        }
    }

    private static async Task<EntityPathResult> FollowPathAsync(IEntityReader reader, EntityId root, EntityProperty first,
        EntityProperty second, bool includeRoot, AttachmentAllowance allowance, CancellationToken deadline,
        CancellationToken cancellation)
    {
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
