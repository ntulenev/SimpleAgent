using SimpleAgent.Models.Entities;

namespace SimpleAgent.Abstractions;

/// <summary>Resolves ambiguous names and follows explicit Wikidata relations.</summary>
public interface IEntityReader
{
    /// <summary>Finds candidate items by label and disambiguating keywords.</summary>
    /// <param name="query">The English name, optionally qualified with a year or type.</param>
    /// <param name="token">Cancellation of the agent task.</param>
    Task<EntityLookupResult> SearchAsync(string query, CancellationToken token);

    /// <summary>Reads one property from a selected item.</summary>
    /// <param name="id">The selected Q-number.</param>
    /// <param name="property">The relation to follow.</param>
    /// <param name="token">Cancellation of the agent task.</param>
    Task<EntityLookupResult> FollowAsync(EntityId id, EntityProperty property, CancellationToken token);
}
