namespace SealBot;

/// <summary>Identifies where a document, retained attachment or citation appeared in a project.</summary>
/// <param name="Chat">Conversation containing the source.</param>
/// <param name="Position">One-based answer position.</param>
/// <param name="Source">Original display label without attachment bytes.</param>
internal sealed record ProjectSource(ChatHeader Chat, int Position, string Source)
{
    public string Label => $"{Source} · {Chat.Title} · #{Position}";
}
