namespace SimpleAgent.Hosting;

/// <summary>A user-selected input with a digest to detect edits between attempts.</summary>
/// <param name="Path">Full local path, kept out of model prompts.</param>
/// <param name="Digest">SHA-256 of the approved document.</param>
public sealed record WorkFile(string Path, string Digest);
