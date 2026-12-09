namespace SimpleAgent.Models.Entities;

/// <summary>A Wikidata item with its English label and disambiguating description.</summary>
public sealed class EntityItem
{
    /// <summary>Creates a bounded item description from a Wikidata response.</summary>
    /// <param name="id">The Wikidata item identifier.</param>
    /// <param name="label">The English label or the item ID when there is no label.</param>
    /// <param name="description">Optional English disambiguating text.</param>
    public EntityItem(EntityId id, string label, string description)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentNullException.ThrowIfNull(description);
        Id = id;
        Label = SingleLine(label);
        Description = SingleLine(description);
    }

    private static string SingleLine(string text)
    {
        string line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return string.Concat(line.EnumerateRunes().Take(MAX_CHARACTERS));
    }

    /// <summary>Gets the item identifier.</summary>
    public EntityId Id { get; }
    /// <summary>Gets the item label.</summary>
    public string Label { get; }
    /// <summary>Gets the description used to distinguish similar items.</summary>
    public string Description { get; }
    /// <summary>Gets the label and identifier shown for relation endpoints.</summary>
    public string Display => $"{Label} ({Id.Value})";
    /// <summary>Gets the candidate or selection shown in the inspector.</summary>
    public string Details => Description.Length == 0 ? Display : $"{Display} · {Description}";

    private const int MAX_CHARACTERS = 100;
}
