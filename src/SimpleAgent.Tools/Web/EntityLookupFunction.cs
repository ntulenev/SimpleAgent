using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Entities;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Maps the two entity lookup operations to bounded Wikidata reads.</summary>
internal static class EntityLookupFunction
{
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
            using var json = ToolArguments.Parse(call.Arguments);
            string entity = json.RootElement.Required(JsonFields.ENTITY);
            if (!allowance.TryLookupEntity())
            {
                return ToolExecution.Failed(call, "The task's entity lookup limit has been reached.");
            }

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(_deadline);
            var args = json.RootElement;
            string property = args.Required(JsonFields.PROPERTY);
            if (call.Name == ToolNames.ENTITY_LOOKUP && property == SEARCH)
            {
                return ToolExecution.FromEntity(call, await reader.SearchAsync(entity, deadline.Token));
            }

            var requested = EntityProperty.Parse(property);
            bool path = call.Name == ToolNames.ENTITY_PATH;
            var via = path ? EntityProperty.Parse(args.Required(JsonFields.VIA)) : null;
            bool compare = path && args.GetProperty(INCLUDE_ROOT_KEY).GetBoolean();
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

    private static async Task<EntityPathResult> FollowPathAsync(IEntityReader reader,
        EntityId root, EntityProperty first,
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

    private const string INCLUDE_ROOT_KEY = "include_root";
}
