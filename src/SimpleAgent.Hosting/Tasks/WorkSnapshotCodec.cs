using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace SimpleAgent.Hosting;

/// <summary>Maps stored task snapshots and schedule columns to their typed representations.</summary>
internal static class WorkSnapshotCodec
{
    internal static WorkItem Decode(string json, string name)
    {
        try
        {
            var item = JsonSerializer.Deserialize<WorkItem>(json);
            if (item is null || item.Name != name || !MemoryOptions.IsProfileName(name)
                || item.Limits is null || item.Steps.IsDefault || item.Results.IsDefault
                || item.Results.Length > item.Steps.Length || !Enum.IsDefined(item.State))
            {
                throw new InvalidDataException("Invalid saved task.");
            }
            return item;
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        {
            throw new InvalidDataException("Invalid saved task.", error);
        }
    }

    internal static void Bind(SqliteCommand command, WorkItem item)
    {
        command.Parameters.AddWithValue("$body", JsonSerializer.Serialize(item));
        command.Parameters.AddWithValue("$updated", item.Updated.UtcTicks);
    }

    internal static (WorkSchedule Trigger, WorkItem Template)? ReadSchedule(SqliteDataReader row)
    {
        try
        {
            var trigger = Trigger(row);
            trigger.Validate();
            var item = Decode(row.GetString(row.GetOrdinal("body")), trigger.Name);
            if (item.State != WorkState.Paused || item.Steps.IsEmpty || !item.Results.IsEmpty || !item.Buffered.IsEmpty
                || item.PendingDraft is not null || item.ScheduledBy is not null || item.MissingUsage)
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

    private static WorkSchedule Trigger(SqliteDataReader row) => new(row.GetString(row.GetOrdinal("name")),
        new DateTimeOffset(row.GetInt64(row.GetOrdinal("due")), TimeSpan.Zero),
        row.GetString(row.GetOrdinal("frequency")), row.GetInt32(row.GetOrdinal("priority")));
}
