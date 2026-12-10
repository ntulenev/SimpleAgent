namespace SimpleAgent.Models.Entities;

/// <summary>A canonical Wikidata item identifier used to follow an observed link.</summary>
public sealed record EntityId
{
    /// <summary>Parses a Wikidata Q-number.</summary>
    /// <param name="value">The item identifier returned by Wikidata.</param>
    public EntityId(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length is < 2 or > MAX_LENGTH || value[0] != ITEM_PREFIX || value[1] == FIRST_DIGIT ||
            value.AsSpan(1).ContainsAnyExceptInRange(FIRST_DIGIT, LAST_DIGIT))
        {
            throw new FormatException("Select a Wikidata item ID such as Q42.");
        }

        Value = value;
    }

    /// <summary>Identifies ID-shaped input so an invalid Q-number is not silently searched as a name.</summary>
    /// <param name="value">The trimmed tool argument.</param>
    public static bool LooksLikeIdentifier(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Length > 1 && char.ToUpperInvariant(value[0]) is ITEM_PREFIX or PROPERTY_PREFIX &&
            char.IsDigit(value[1]);
    }

    /// <summary>Gets the wire identifier.</summary>
    public string Value { get; }

    private const char FIRST_DIGIT = '0';
    private const char LAST_DIGIT = '9';
    private const char PROPERTY_PREFIX = 'P';
    private const char ITEM_PREFIX = 'Q';
    private const int MAX_LENGTH = 16;
}
