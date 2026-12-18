namespace SimpleAgent.Models.Documents;

/// <summary>A line of plain report content with optional heading emphasis.</summary>
/// <param name="Text">User-visible text without format-specific markup.</param>
/// <param name="Heading">Whether this paragraph starts a section.</param>
public sealed record ReportParagraph(string Text, bool Heading = false);
