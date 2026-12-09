namespace SimpleAgent.Models.Documents;

/// <summary>A paragraph or table row, with the heading and location from the Word document body.</summary>
/// <param name="Section">The nearest preceding heading, or the document body label.</param>
/// <param name="Location">The paragraph number or table and row numbers.</param>
/// <param name="Text">The searchable paragraph or labeled cell values.</param>
public sealed record WordPassage(string Section, string Location, string Text);
