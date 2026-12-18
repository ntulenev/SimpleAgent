using System.Collections.Immutable;

namespace SealBot;

/// <summary>Identifies the compacted prefix and the exact exchanges retained across compactions.</summary>
/// <param name="Through">Number of completed exchanges when compaction last ran.</param>
/// <param name="Pins">One-based exchange positions to preserve in full.</param>
internal sealed record ChatSelection(int Through, ImmutableSortedSet<int> Pins)
{
    internal static ChatSelection Empty { get; } = new(0, []);

    internal ChatSelection Prefix(int count) =>
        new(Math.Min(Through, count), [.. Pins.Where(position => position <= count)]);

    internal ChatSelection Toggle(int position, int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(position, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(position, count);
        return new ChatSelection(count, Pins.Contains(position) ? Pins.Remove(position) : Pins.Add(position));
    }
}
