using System.Collections.Immutable;
using SimpleAgent.Mcp;
using SimpleAgent.Models.Documents;

namespace SimpleAgent.Hosting;

/// <summary>Provides the explicitly selected local resources and external tools for a saved task.</summary>
internal interface IWorkResources
{
    /// <summary>Snapshots each selected file in order.</summary>
    /// <param name="paths">Approved source paths.</param>
    /// <param name="token">Cancels hashing.</param>
    Task<ImmutableArray<WorkFile>> CaptureAsync(IEnumerable<string> paths, CancellationToken token);

    /// <summary>Opens the task inputs after matching their original digests.</summary>
    /// <param name="inputs">Approved file snapshots.</param>
    /// <param name="token">Cancels decoding.</param>
    Task<IReadOnlyList<Attachment>> LoadAsync(ImmutableArray<WorkFile> inputs, CancellationToken token);

    /// <summary>Reads relevant notes from a private workspace for this task.</summary>
    /// <param name="profile">Explicitly selected memory profile.</param>
    /// <param name="goal">Search query for the notes.</param>
    IReadOnlyList<string> Recall(string profile, string goal);

    /// <summary>Gets the fingerprint for dispatch without connecting or requiring a configuration.</summary>
    string? AvailableConnectorId { get; }

    /// <summary>Returns the fingerprint of the allowed external tools.</summary>
    string ConnectorId();

    /// <summary>Opens the approved connectors after verifying their configuration.</summary>
    /// <param name="expected">Stored configuration fingerprint.</param>
    /// <param name="token">Cancels connection setup.</param>
    Task<IMcpSession> ConnectAsync(string expected, CancellationToken token);
}
