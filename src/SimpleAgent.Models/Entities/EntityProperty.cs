using System.Collections.Immutable;

namespace SimpleAgent.Models.Entities;

/// <summary>An item-valued Wikidata property supported by the lookup tool.</summary>
public sealed class EntityProperty
{
    private EntityProperty(string name, string code)
    {
        Name = name;
        Code = code;
    }

    /// <summary>Resolves a function argument to its Wikidata property.</summary>
    /// <param name="name">The English property name advertised by the tool.</param>
    public static EntityProperty Parse(string name) =>
        _properties.FirstOrDefault(p => p.Name == name) ?? throw new FormatException("Unknown entity property.");

    /// <summary>Gets the names available to the model.</summary>
    public static IEnumerable<string> Names => _properties.Select(p => p.Name);
    /// <summary>Gets the readable tool name.</summary>
    public string Name { get; }
    /// <summary>Gets the corresponding Wikidata property identifier.</summary>
    public string Code { get; }

    private static readonly ImmutableArray<EntityProperty> _properties =
    [
        new("director", "P57"), new("place_of_birth", "P19"), new("child", "P40"), new("mother", "P25"),
        new("father", "P22"), new("spouse", "P26"), new("award_received", "P166"), new("author", "P50"),
        new("country", "P17"), new("occupation", "P106"), new("instance_of", "P31")
    ];
}
