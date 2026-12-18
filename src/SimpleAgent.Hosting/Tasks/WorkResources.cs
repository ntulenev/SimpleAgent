using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SimpleAgent.Logic;
using SimpleAgent.Mcp;
using SimpleAgent.Models.Documents;

namespace SimpleAgent.Hosting;

/// <summary>Reads task files and memory, and connects to the configured MCP allowlist.</summary>
internal sealed class WorkResources : IWorkResources
{
    /// <summary>Uses the host settings for this task's resource access.</summary>
    /// <param name="memory">Local profile search independent of interactive memory.</param>
    /// <param name="connections">Validated task connector settings.</param>
    /// <param name="run">Current host permissions.</param>
    /// <param name="loader">Dispatcher for approved task inputs.</param>
    public WorkResources(ILocalRecall memory, IOptions<WorkConnections> connections,
        IOptions<RunOptions> run, SimpleAgent.Abstractions.IAttachmentLoader loader)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(loader);
        _loader = loader;
        _memory = memory;
        _connections = connections.Value;
        _run = run.Value;
    }

    /// <inheritdoc/>
    public async Task<ImmutableArray<WorkFile>> CaptureAsync(IEnumerable<string> paths, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var inputs = ImmutableArray.CreateBuilder<WorkFile>();
        foreach (var path in paths)
        {
            inputs.Add((await ReadSnapshotAsync(path, token)).File);
        }
        return inputs.ToImmutable();
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Attachment>> LoadAsync(ImmutableArray<WorkFile> inputs, CancellationToken token)
    {
        var files = new List<Attachment>();
        foreach (var file in inputs)
        {
            var snapshot = await ReadSnapshotAsync(file.Path, token);
            if (snapshot.File != file)
            {
                throw new InvalidDataException("An input changed. Restore the original document.");
            }
            using var stream = new MemoryStream(snapshot.Bytes, writable: false);
            files.Add(await _loader.ReadAsync(stream, Path.GetFileName(file.Path), true, token));
        }
        token.ThrowIfCancellationRequested();
        return files.ToImmutableArray();
    }

    private static async Task<(WorkFile File, byte[] Bytes)> ReadSnapshotAsync(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        path = Path.GetFullPath(path);
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".txt" or ".md" or ".pdf" or ".docx" or ".csv" or ".xlsx" or ".json")
            || new Uri(path).IsUnc || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new ArgumentException("Choose local TXT, MD, PDF, DOCX, CSV, XLSX or JSON files.");
        }
        await using var stream = File.OpenRead(path);
        long length = stream.Length;
        if (length > MAX_BYTES)
        {
            throw new InvalidDataException("A task document exceeds 4 MiB.");
        }
        var bytes = new byte[checked((int)length)];
        await stream.ReadExactlyAsync(bytes, token);
        if (stream.Length != length)
        {
            throw new InvalidDataException("A task document changed while being read.");
        }
        token.ThrowIfCancellationRequested();
        return (new WorkFile(path, Convert.ToHexString(SHA256.HashData(bytes))), bytes);
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> Recall(string profile, string goal)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(goal);
        return _memory.Recall(profile, goal);
    }

    /// <inheritdoc/>
    public Task<IMcpSession> ConnectAsync(string expected, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (expected != ConnectorId())
        {
            throw new InvalidOperationException("Restore the task MCP configuration.");
        }
        return McpToolSession.OpenAsync(Options.Create(Connections()), token);
    }

    private McpOptions Connections()
    {
        if (_run.AgentPolicies.ExternalMcp == ToolPermission.Deny)
        {
            throw new InvalidOperationException("External tools are disabled by the host.");
        }
        return _connections.Settings
            ?? throw new InvalidOperationException("Set SimpleAgent__Tasks__McpConfig to a trusted allowlist.");
    }

    /// <inheritdoc/>
    public string? AvailableConnectorId =>
        _connections.Settings is null || _run.AgentPolicies.ExternalMcp == ToolPermission.Deny ? null : ConnectorId();

    /// <inheritdoc/>
    public string ConnectorId() => Convert.ToHexString(
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(Connections())));

    private const int MAX_BYTES = 4 * 1024 * 1024;
    private readonly SimpleAgent.Abstractions.IAttachmentLoader _loader;
    private readonly ILocalRecall _memory;
    private readonly WorkConnections _connections;
    private readonly RunOptions _run;
}
