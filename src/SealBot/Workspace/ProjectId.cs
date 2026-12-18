namespace SealBot;

/// <summary>Identifies a workspace independently of its member conversations.</summary>
/// <param name="Value">Unique key assigned at creation.</param>
internal readonly record struct ProjectId(Guid Value);
