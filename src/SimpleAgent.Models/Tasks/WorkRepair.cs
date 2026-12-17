namespace SimpleAgent.Hosting;

/// <summary>A machine-readable reason for rejecting a checked document read.</summary>
/// <param name="Code">Stable error category for the reader.</param>
/// <param name="Reference">Required calculation operand when the failure concerns a fact.</param>
/// <param name="Category">Unique subject shared by the goal and this document, when available.</param>
/// <param name="Condition">Unique condition shared by the goal and this document, when available.</param>
public sealed record WorkRepair(string Code, string? Reference, string? Category, string? Condition);
