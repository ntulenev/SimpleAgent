namespace SimpleAgent.Hosting;

/// <summary>Remaining Codex usage for one time window.</summary>
/// <param name="Minutes">Window length in minutes.</param>
/// <param name="Remaining">Percentage remaining.</param>
/// <param name="Reset">Time when the limit resets.</param>
internal sealed record ChatLimit(int? Minutes, double Remaining, DateTimeOffset? Reset);
