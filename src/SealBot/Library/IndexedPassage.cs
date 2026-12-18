using SimpleAgent.Models.Documents;

namespace SealBot;

/// <summary>A ranked candidate with local verification data kept outside the prompt.</summary>
/// <param name="Id">Stable row key until the source changes.</param>
/// <param name="Path">Approved source file.</param>
/// <param name="Digest">Hash of the bytes used to extract the text.</param>
/// <param name="Passage">Located literal excerpt.</param>
internal sealed record IndexedPassage(long Id, string Path, string Digest, KnowledgePassage Passage);
