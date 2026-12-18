using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Data.Sqlite;
using SimpleAgent.Logic;

namespace SimpleAgent.Hosting;

/// <summary>Maps stored task snapshots and schedule columns to their typed representations.</summary>
internal static class WorkSnapshotCodec
{
    internal static WorkItem Decode(string json, string name, long? generation = null)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            bool versioned = root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty(nameof(WorkItem.SchemaVersion), out var version)
                && version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out int number) && number != 0;
            // Stored policies must prove their original ceilings even on pre-versioned rows.
            bool legacyPolicy = generation == 0 && !versioned && root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty(nameof(WorkItem.Policy), out var policy)
                && policy.ValueKind != JsonValueKind.Null;
            var item = root.Deserialize<WorkItem>(versioned ? _versioned : legacyPolicy ? _legacyPolicy : _options);
            if (item is null || item.Name != name || item.SchemaVersion is not (0 or INITIAL or CURRENT)
                || generation.HasValue && item.SchemaVersion != generation
                || versioned && item.Policy is null
                || item.SchemaVersion == CURRENT && !root.TryGetProperty(nameof(WorkItem.RequiresTurnReview), out _))
            {
                throw new InvalidDataException("Invalid saved task.");
            }
            if (legacyPolicy && !root.GetProperty(nameof(WorkItem.Policy))
                .TryGetProperty(nameof(WorkExecutionPolicy.MaxTurns), out _))
            {
                item = item with { RequiresTurnReview = true };
            }
            if (!versioned && !item.Timeline.IsDefault && item.Requests > item.Timeline.Length)
            {
                // Capture charges from before request logs existed only at the unversioned import boundary.
                long prior = item.Tokens;
                foreach (var row in item.Timeline)
                {
                    if (row?.Total is > 0 && row.Total <= prior)
                    {
                        prior -= row.Total.Value;
                    }
                }
                item = item with { PriorRequests = item.Requests - item.Timeline.Length, PriorTokens = prior };
            }
            WorkInvariants.Validate(item);
            return item;
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        {
            throw new InvalidDataException("Invalid saved task.", error);
        }
    }

    internal static string Encode(WorkItem item)
    {
        WorkInvariants.Validate(item);
        // Unversioned tasks predating policies remain readable until the host captures their policy.
        return JsonSerializer.Serialize(item.Policy is null ? item : item with { SchemaVersion = CURRENT }, _options);
    }

    internal static void Bind(SqliteCommand command, WorkItem item)
    {
        command.Parameters.AddWithValue("$generation", item.Policy is null ? 0 : CURRENT);
        command.Parameters.AddWithValue("$body", Encode(item));
        command.Parameters.AddWithValue("$updated", item.Updated.UtcTicks);
    }

    internal static WorkItem ReadStored(SqliteDataReader row, string name)
    {
        if (row["generation"] is not long generation || row["body"] is not string json)
        {
            throw new InvalidDataException("Invalid stored task columns.");
        }
        return Decode(json, name, generation);
    }

    internal static (WorkSchedule Trigger, WorkItem Template)? ReadSchedule(SqliteDataReader row)
    {
        try
        {
            var trigger = Trigger(row);
            trigger.Validate();
            var item = ReadStored(row, trigger.Name);
            if (!item.CanSchedule)
            {
                return null;
            }
            return (trigger, item);
        }
        catch (Exception error) when (error is InvalidDataException or ArgumentException or FormatException
            or OverflowException or InvalidCastException)
        {
            return null;
        }
    }

    internal static string UnnamedRow(SqliteDataReader row) => $"<invalid name, row {row["rowid"]}>";

    private static WorkSchedule Trigger(SqliteDataReader row)
    {
        if (row["name"] is not string name || row["due"] is not long ticks
            || row["frequency"] is not string frequency || row["priority"] is not long priority
            || row["stamp"] is not string stamp)
        {
            throw new InvalidDataException("Invalid stored schedule columns.");
        }
        return new WorkSchedule(name, new DateTimeOffset(ticks, TimeSpan.Zero), frequency, checked((int)priority))
        {
            Stamp = stamp
        };
    }

    private static void RequirePermissions(JsonTypeInfo info)
    {
        if (info.Type == typeof(AgentPolicies))
        {
            foreach (var field in info.Properties.Where(field => field.PropertyType == typeof(ToolPermission)))
            {
                field.IsRequired = true;
            }
        }
    }

    private static void RequireLegacyLimits(JsonTypeInfo info)
    {
        RequireLimits(info);
        if (info.Type == typeof(WorkExecutionPolicy))
        {
            info.Properties.Single(field => field.Name == nameof(WorkExecutionPolicy.MaxTurns)).IsRequired = false;
        }
    }

    private static void RequireLimits(JsonTypeInfo info)
    {
        if (info.Type == typeof(AgentPolicies) || info.Type == typeof(WorkExecutionPolicy)
            || info.Type == typeof(WorkOptions))
        {
            foreach (var field in info.Properties.Where(field => field.Set is not null))
            {
                // A missing nullable ceiling must not silently become an explicit unlimited value.
                field.IsRequired = true;
            }
        }
    }

    private static void RequireExecutionState(JsonTypeInfo info)
    {
        if (info.Type != typeof(WorkItem))
        {
            return;
        }
        foreach (var field in info.Properties)
        {
            if (field.Name is nameof(WorkItem.State) or nameof(WorkItem.ReviewPlan) or nameof(WorkItem.Validate)
                or nameof(WorkItem.Requests) or nameof(WorkItem.Tokens) or nameof(WorkItem.Tools)
                or nameof(WorkItem.Timeline) or nameof(WorkItem.MissingUsage) or nameof(WorkItem.Elapsed)
                or nameof(WorkItem.UseWorkflow) or nameof(WorkItem.FixedOperands) or nameof(WorkItem.Revision)
                or nameof(WorkItem.Steps) or nameof(WorkItem.Results) or nameof(WorkItem.Evidence)
                or nameof(WorkItem.Buffered) or nameof(WorkItem.PendingDraft) or nameof(WorkItem.Approval)
                or nameof(WorkItem.Parallel) or nameof(WorkItem.Repairs) or nameof(WorkItem.Replans)
                or nameof(WorkItem.AccountId) or nameof(WorkItem.ScheduledBy) or nameof(WorkItem.KnowledgeCount)
                or nameof(WorkItem.Files) or nameof(WorkItem.Notes) or nameof(WorkItem.Skill)
                or nameof(WorkItem.ConnectorId) or nameof(WorkItem.Web) or nameof(WorkItem.Route)
                or nameof(WorkItem.Attempt) or nameof(WorkItem.Updated)
                or nameof(WorkItem.Rejections) or nameof(WorkItem.Replies))
            {
                field.IsRequired = true;
            }
        }
    }

    private static void OrderSourceFields(JsonTypeInfo info)
    {
        if (info.Type == typeof(WorkSource))
        {
            info.Properties.Single(field => field.Name == nameof(WorkSource.Id)).Order = SOURCE_ID_ORDER;
        }
    }

    private const int SOURCE_ID_ORDER = -1;
    private const int INITIAL = 1;
    private const int CURRENT = 2;
    private static readonly JsonSerializerOptions _options = new()
    {
        AllowDuplicateProperties = false,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { RequirePermissions, OrderSourceFields } }
    };
    private static readonly JsonSerializerOptions _legacyPolicy = new(_options)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { RequireLegacyLimits, OrderSourceFields } }
    };
    private static readonly JsonSerializerOptions _versioned = new(_options)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { RequireLimits, RequireExecutionState, OrderSourceFields }
        }
    };
}
