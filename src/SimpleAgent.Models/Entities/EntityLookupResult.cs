using System.Collections.Immutable;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Models.Entities;

/// <summary>The observed candidates or outgoing links from one Wikidata lookup.</summary>
public sealed class EntityLookupResult
{
    private EntityLookupResult(IEnumerable<(string Label, string Value)> rows, SourceCitation? source)
    {
        Rows = [.. rows];
        Source = source;
        Output = string.Join("\n", Rows.Select(row => $"{row.Label}: {row.Value}"));
        if (source is not null)
        {
            Output += $"\nSource: {source.Url}";
        }
    }

    /// <summary>Lists candidates without selecting an entity on the model's behalf.</summary>
    /// <param name="items">The items found in search order.</param>
    public static EntityLookupResult Candidates(IEnumerable<EntityItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var choices = items.DistinctBy(item => item.Id).Take(MAX_CANDIDATES).ToImmutableArray();
        return new(choices.Select(item => ("Candidate", item.Details))
            .DefaultIfEmpty(("Search", "No candidates. Try a shorter name or add a year or type.")), null)
        { Choices = choices };
    }

    /// <summary>Records the selected item, the property read and its observed values.</summary>
    /// <param name="item">The explicitly selected source of the relations.</param>
    /// <param name="property">The relation followed.</param>
    /// <param name="targets">The returned target items and optional statement years.</param>
    /// <param name="total">The total number of non-deprecated item-valued statements.</param>
    public static EntityLookupResult Relations(EntityItem item, EntityProperty property,
        IEnumerable<(EntityItem Item, string? Year)> targets, int total)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(targets);
        List<(string, string)> rows = [("Selected", item.Details)];
        string relation = $"{property.Name.Replace('_', ' ')} ({property.Code})";
        var shownTargets = targets.Take(MAX_RELATIONS).ToArray();
        foreach (var target in shownTargets)
        {
            string year = target.Year is null ? string.Empty : $" · year {target.Year}";
            rows.Add(("Relation", $"{relation} → {target.Item.Display}{year}"));
        }

        int shown = rows.Count - 1;
        if (shown == 0 || shown < total)
        {
            rows.Add(("Statements", $"{relation} · showing {shown} of {total}"));
        }

        var source = new SourceCitation(item.Label, $"https://www.wikidata.org/wiki/{item.Id.Value}#{property.Code}");
        return new(rows, source)
        {
            Selected = item,
            Property = property,
            Destinations = [.. shownTargets.Select(target => target.Item).DistinctBy(target => target.Id)]
        };
    }

    /// <summary>Gets the typed items returned by a name search.</summary>
    public ImmutableArray<EntityItem> Choices { get; private init; } = [];

    /// <summary>Gets the source item of a property read.</summary>
    public EntityItem? Selected { get; private init; }
    /// <summary>Gets the property that produced the observed statements.</summary>
    public EntityProperty? Property { get; private init; }
    /// <summary>Gets the distinct destination items in returned statement order.</summary>
    public ImmutableArray<EntityItem> Destinations { get; private init; } = [];

    /// <summary>Gets the evidence shared by the console and the model.</summary>
    public ImmutableArray<(string Label, string Value)> Rows { get; }
    /// <summary>Gets the selected item and property as a citable URL.</summary>
    public SourceCitation? Source { get; }
    /// <summary>Gets the text submitted to the model.</summary>
    public string Output { get; }

    /// <summary>Maximum candidates returned for a name.</summary>
    public const int MAX_CANDIDATES = 6;
    /// <summary>Maximum outgoing statements returned for a property.</summary>
    public const int MAX_RELATIONS = 12;
}
