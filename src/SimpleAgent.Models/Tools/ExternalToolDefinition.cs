namespace SimpleAgent.Models.Tools;

/// <summary>Describes a function offered by an external tool session.</summary>
/// <param name="Name">The model-facing function name.</param>
/// <param name="Description">The tool's purpose and expected usage.</param>
/// <param name="InputSchema">The JSON schema for the function arguments.</param>
public sealed record ExternalToolDefinition(string Name, string Description, string InputSchema);
