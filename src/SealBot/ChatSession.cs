using System.Diagnostics;
using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.Mcp;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using SimpleAgent.OpenAI;
using SimpleAgent.Terminal;
using SimpleAgent.Tools;

namespace SealBot;

/// <summary>Connects one in-memory desktop conversation to the shared agent and MCP sessions.</summary>
internal sealed class ChatSession : IAsyncDisposable, IRunObserver, IResponseProgress, IResponseDiagnostics,
    IUserClarification
{
    internal ChatSession(Action<string, string?, string> report, Func<string, CancellationToken, Task<string>> ask)
    {
        _report = report;
        _ask = ask;
    }

    internal IReadOnlyDictionary<string, string[]>? Servers => _mcp?.ConnectedServers;

    internal void ResetConversation()
    {
        _previous = null;
        _files = [];
        _runTokens = 0;
    }

    internal async Task ConnectAsync(string path, CancellationToken token)
    {
        Trace("MCP discovery", $"Opening configuration {Path.GetFileName(path)}");
        var command = new Command(string.Empty, false, null, true, true) { McpConfigPath = path };
        using var host = Composition.Build(command);
        var next = await McpToolSession.OpenAsync(host.Services.GetRequiredService<IOptions<McpOptions>>(), token);
        var previous = _mcp;
        _mcp = next;
        foreach (var (name, tools) in next.ConnectedServers)
        {
            Trace("MCP connected", $"{name} · {tools.Length} permitted tools\n{string.Join(", ", tools)}");
        }
        if (previous is not null)
        {
            await previous.DisposeAsync();
        }
    }

    internal async Task<string> SendAsync(string text, string[] paths, CancellationToken token)
    {
        _runTokens = 0;
        var command = new Command(text, false, null, true, true);
        using var host = Composition.BuildDesktop(command, services =>
        {
            services.AddSingleton<IRunObserver>(this);
            services.AddSingleton<IResponseProgress>(this);
        });
        host.Services.GetRequiredService<IStartupValidator>().Validate();
        var options = host.Services.GetRequiredService<IOptions<RunOptions>>().Value;
        Trace("Run configuration", $"Turn limit: {options.MaxTurns}\nConnected MCP servers: {Servers?.Count ?? 0}");
        List<Attachment> files = [];
        foreach (string path in paths)
        {
            token.ThrowIfCancellationRequested();
            files.Add(await AttachmentReader.LoadAsync(path, token));
            Detail("File", Path.GetFileName(path));
        }

        var task = AgentTask.ForChat(text, paths.Length == 0 ? _files : files, _previous);
        Trace("Attachments", task.Files.IsEmpty ? "No files in context." :
            string.Join("\n", task.Files.Select((file, index) => $"{index + 1}. {file.Name}")));
        if (_mcp is not null)
        {
            task = task.WithExternalTools(_mcp.Definitions);
        }

        var result = await host.Services.GetRequiredService<AgentRunner>().RunAsync(task, token, _mcp, this);
        token.ThrowIfCancellationRequested();
        _previous = result.FinalResponse;
        _files = task.Files;
        foreach (var source in result.Sources)
        {
            Detail(source.Title, source.Url);
        }
        Trace("Run totals", $"{result.Turns} model turns · {result.Executions.Length} tool calls · " +
            $"{result.Tokens?.ToString() ?? "unreported"} tokens · {result.Sources.Length} sources");

        return result.Answer;
    }

    /// <inheritdoc/>
    public async Task<ToolExecution> AskAsync(FunctionCall call, CancellationToken token)
    {
        string? question = ConsoleClarification.ReadQuestion(call.Arguments);
        if (question is null)
        {
            return ToolExecution.Failed(call, "Expected one short clarification question.");
        }

        string reply = await _ask(question, token);
        return ToolExecution.FromClarification(call, reply);
    }

    /// <inheritdoc/>
    public void Detail(string name, string detail) => _report(name, detail, detail);

    /// <inheritdoc/>
    public void Trace(string name, string description) => _report(name, null, description);

    /// <inheritdoc/>
    public void ModelStarted(int turn)
    {
        _modelTimer.Restart();
        Detail("Model", $"Turn {turn}");
    }

    /// <inheritdoc/>
    public void ModelFinished(ModelTurn response)
    {
        _runTokens += response.Tokens;
        string summary = response.Calls.IsEmpty ? "Complete" : $"Tool calls: {response.Calls.Length}";
        _report("Model response", summary, $"{response.Id.Value} · {_modelTimer.Elapsed.TotalMilliseconds:N0} ms\n" +
            $"{summary} · {response.Sources.Length} citations\n" +
            $"Responses tokens this turn: {response.Tokens?.ToString("N0") ?? "unreported"} · " +
            $"run to date: {_runTokens?.ToString("N0") ?? "unreported"}");
    }

    /// <inheritdoc/>
    public void ToolStarted(FunctionCall call)
    {
        _toolTimer.Restart();
        bool external = _mcp?.Definitions.Any(tool => tool.Name == call.Name) == true;
        _report(call.Name, Preview(call.Arguments), $"{(external ? "MCP" : "Local")} call {call.Id.Value}\n" +
            $"Arguments\n{call.Arguments}");
    }

    /// <inheritdoc/>
    public void ToolFinished(ToolExecution result)
    {
        string output = result.Call.Name == ToolNames.ASK_USER && result.Error is null
            ? "Clarification received" : result.Error ?? result.Output;
        string status = result.Error is null ? "Completed" : "Failed";
        string image = result.Image is { } preview
            ? $"\nJPEG preview: {preview.Width} × {preview.Height} · {preview.Jpeg.Length:N0} bytes" : string.Empty;
        _report(result.Call.Name, Preview(output), $"{status} · {result.Call.Id.Value} · " +
            $"{_toolTimer.Elapsed.TotalMilliseconds:N0} ms\n{output}{image}");
    }

    /// <inheritdoc/>
    public void CheckpointObserved(TaskCheckpoint checkpoint, int remainingTurns) =>
        _report(checkpoint.Requirement, checkpoint.Evidence,
            $"{(checkpoint.Verified ? "Verified" : "Retry")} · {remainingTurns} turns remaining\n" +
            $"Source: {checkpoint.Source}\n{checkpoint.Evidence}");

    private static string Preview(string value) =>
        value.Length <= MAX_PREVIEW_LENGTH ? value : value[..MAX_PREVIEW_LENGTH] + "…";

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => _mcp?.DisposeAsync() ?? ValueTask.CompletedTask;

    private const int MAX_PREVIEW_LENGTH = 600;
    private readonly Action<string, string?, string> _report;
    private readonly Stopwatch _modelTimer = new();
    private readonly Stopwatch _toolTimer = new();
    private readonly Func<string, CancellationToken, Task<string>> _ask;
    private ResponseId? _previous;
    private long? _runTokens;
    private IReadOnlyList<Attachment> _files = [];
    private McpToolSession? _mcp;
}
