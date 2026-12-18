namespace SealBot;

/// <summary>A prefix to clone atomically with the first successful follow-up in a branch.</summary>
/// <param name="Source">Chat revision that supplied the displayed context.</param>
/// <param name="Count">Number of completed exchanges to preserve.</param>
internal sealed record ChatOrigin(ChatHeader Source, int Count);
