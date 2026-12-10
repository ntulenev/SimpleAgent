using System.Text.Json.Serialization;

namespace SimpleAgent.Mcp;

/// <summary>Defines the external tool servers selected for a live run.</summary>
internal sealed class McpOptions
{
    [JsonPropertyName("mcpServers")]
    public Dictionary<string, McpServerOptions?>? Servers { get; set; }
}
