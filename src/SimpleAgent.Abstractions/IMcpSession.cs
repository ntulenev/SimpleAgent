using System.Collections.Immutable;
using SimpleAgent.Abstractions;

namespace SimpleAgent.Mcp;

/// <summary>Owns a set of discovered external tools and their live connections.</summary>
public interface IMcpSession : IExternalTools, IAsyncDisposable
{
    /// <summary>Gets a snapshot of the permitted tool names for each server.</summary>
    IReadOnlyDictionary<string, ImmutableArray<string>> ServerTools =>
        ConnectedServers.ToImmutableDictionary(pair => pair.Key, pair => pair.Value.ToImmutableArray());

    /// <summary>Gets tool names in the legacy array format.</summary>
    IReadOnlyDictionary<string, string[]> ConnectedServers { get; }
}
