namespace SealBot;

/// <summary>Statistics for the last committed scan.</summary>
/// <param name="Files">Current file count.</param>
/// <param name="Chunks">Number of indexed passages.</param>
/// <param name="Updated">Files added or changed.</param>
/// <param name="Removed">Files removed from the selection.</param>
internal sealed record IndexSummary(int Files, int Chunks, int Updated, int Removed);
