using System.Text.Json.Serialization;

namespace SimpleAgent.Mcp;

/// <summary>Defines the external tool servers selected for a live run.</summary>
public sealed class McpOptions
{
    /// <summary>Checks all server aliases and transports before any connection is opened.</summary>
    [JsonIgnore]
    public bool IsValid => Servers?.All(server => !string.IsNullOrWhiteSpace(server.Key)
        && server.Value is { IsValid: true }) == true;

    /// <summary>Gets or sets the configured endpoints by alias.</summary>
    [JsonPropertyName("mcpServers")]
    public Dictionary<string, McpServerOptions?>? Servers { get; set; }
}
