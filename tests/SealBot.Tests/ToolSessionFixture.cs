using System.Collections.Immutable;
using SimpleAgent.Mcp;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SealBot.Tests;

internal sealed class ToolSessionFixture : IMcpSession
{
    internal ToolSessionFixture(string name) =>
        ServerTools = new Dictionary<string, ImmutableArray<string>> { [name] = ["read"] };

    public Task<ToolExecution> ExecuteAsync(FunctionCall call, CancellationToken token) =>
        throw new NotSupportedException();

    public ValueTask DisposeAsync()
    {
        Disposals++;
        return CloseError is null ? ValueTask.CompletedTask : ValueTask.FromException(CloseError);
    }

    public IReadOnlyDictionary<string, ImmutableArray<string>> ServerTools { get; }
    public IReadOnlyDictionary<string, string[]> ConnectedServers =>
        ServerTools.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
    public IReadOnlyList<ExternalToolDefinition> Definitions => [];
    internal Exception? CloseError { get; init; }
    internal int Disposals { get; private set; }
}
