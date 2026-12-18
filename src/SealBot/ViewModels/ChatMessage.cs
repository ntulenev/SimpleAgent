using System.Collections.Immutable;
using SimpleAgent.Models.Documents;

namespace SealBot;

/// <summary>One message in the transcript with the context required for rendering a reply.</summary>
/// <param name="Author">The sender shown above the message.</param>
/// <param name="Text">The original unformatted text.</param>
/// <param name="Kind">The role and presentation of the message.</param>
/// <param name="Question">The original prompt for topic-specific cards.</param>
/// <param name="Connecting">Whether an error belongs to MCP discovery.</param>
internal sealed record ChatMessage(string Author, string Text, MessageKind Kind, string Question, bool Connecting)
{
    internal ImmutableArray<KnowledgePassage> References { get; init; } = [];
    internal LibraryReport? Retrieval { get; init; }
    internal int? Position { get; init; }
}
