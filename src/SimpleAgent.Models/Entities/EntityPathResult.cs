using System.Collections.Immutable;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Models.Entities;

/// <summary>A two-hop Wikidata traversal with evidence and completion status for every visible branch.</summary>
public sealed class EntityPathResult
{
    /// <summary>Assembles a path using only the destinations actually observed on the first hop.</summary>
    /// <param name="first">The successful property read from the selected root.</param>
    /// <param name="second">The requested property on each intermediate item.</param>
    /// <param name="branches">One read or one explanation for each distinct intermediate item.</param>
    /// <param name="comparison">The optional comparison read of the second property on the root.</param>
    public EntityPathResult(EntityLookupResult first, EntityProperty second,
        IReadOnlyDictionary<EntityId, (EntityLookupResult? Read, string? Error)> branches,
        (EntityLookupResult? Read, string? Error)? comparison = null)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        ArgumentNullException.ThrowIfNull(branches);
        if (first.Selected is null || first.Property is null || branches.Count != first.Destinations.Length)
        {
            throw new ArgumentException("A path needs a root property read and an outcome for each destination.");
        }

        List<(string, string)> rows = [];
        List<SourceCitation> sources = [];
        AddRead("Hop 1", first, rows, sources);
        if (comparison is { } own && (second != first.Property || !ReferenceEquals(own.Read, first)))
        {
            AddOutcome("Root comparison", first.Selected, own);
        }

        foreach (var target in first.Destinations)
        {
            if (!branches.TryGetValue(target.Id, out var branch))
            {
                throw new ArgumentException("Missing intermediate item in path.", nameof(branches));
            }

            AddOutcome("Hop 2", target, branch);
        }

        Rows = [.. rows];
        Sources = [.. sources.Distinct()];
        Output = string.Join("\n", Rows.Select(row => $"{row.Label}: {row.Value}"));

        void AddOutcome(string heading, EntityItem target, (EntityLookupResult? Read, string? Error) branch)
        {
            if (branch.Read is { } read && read.Selected?.Id == target.Id && read.Property == second &&
                branch.Error is null)
            {
                AddRead(heading, read, rows, sources);
            }
            else if (branch.Read is null && !string.IsNullOrWhiteSpace(branch.Error))
            {
                rows.Add(("Unread", $"{target.Display} · {second.Name} · {branch.Error}"));
            }
            else
            {
                throw new ArgumentException("Unexpected source or relation in the second hop.", nameof(branches));
            }
        }
    }

    private static void AddRead(string hop, EntityLookupResult read, List<(string, string)> rows,
        ICollection<SourceCitation> sources)
    {
        var source = read.Source!;
        rows.Add((hop, $"{read.Property!.Name} ({read.Property.Code})"));
        rows.AddRange(read.Rows);
        rows.Add(("Source", source.Url));
        sources.Add(source);
    }

    /// <summary>Gets the evidence, including explicit empty or unread branches, in traversal order.</summary>
    public ImmutableArray<(string Label, string Value)> Rows { get; }
    /// <summary>Gets citations for each successfully read source property.</summary>
    public ImmutableArray<SourceCitation> Sources { get; }
    /// <summary>Gets the same observed path in the format submitted to the model.</summary>
    public string Output { get; }

    /// <summary>Maximum distinct intermediate items read in one path call.</summary>
    public const int MAX_BRANCHES = 3;
}
