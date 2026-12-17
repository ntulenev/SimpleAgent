using System.Collections.Immutable;

namespace SimpleAgent.Hosting;

/// <summary>Reports unreadable frozen plans separately from usable schedule entries.</summary>
/// <param name="Items">Readable triggers ordered by due time.</param>
/// <param name="Unreadable">Names whose trigger or frozen task could not be decoded.</param>
public sealed record ScheduleListing(ImmutableArray<WorkSchedule> Items, ImmutableArray<string> Unreadable);
