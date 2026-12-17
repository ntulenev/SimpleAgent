using System.Collections.Immutable;

namespace SimpleAgent.Hosting;

/// <summary>Returns readable tasks and identifies records that require manual recovery.</summary>
/// <param name="Items">Decoded snapshots ordered by most recent update.</param>
/// <param name="Unreadable">Names of unreadable rows left unchanged on disk.</param>
public sealed record WorkListing(ImmutableArray<WorkItem> Items, ImmutableArray<string> Unreadable);
