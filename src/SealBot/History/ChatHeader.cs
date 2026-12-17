namespace SealBot;

/// <summary>Identifies one local transcript and the last committed revision seen by the reader.</summary>
/// <param name="Id">Local conversation key, unrelated to provider continuation IDs.</param>
/// <param name="Title">Editable display title.</param>
/// <param name="Model">Model selected for the conversation.</param>
/// <param name="Updated">Time of the last successful turn.</param>
/// <param name="Pinned">Whether to list the chat before recent conversations.</param>
/// <param name="Archived">Whether the chat is in the archive.</param>
/// <param name="Revision">Version for optimistic concurrency checks.</param>
internal sealed record ChatHeader(Guid Id, string Title, string Model, DateTimeOffset Updated, bool Pinned,
    bool Archived, long Revision)
{
    public string Caption => $"{Updated.ToLocalTime():g}   ·   {Model}";
    public string Label => Pinned ? "★  " + Title : Title;
}
