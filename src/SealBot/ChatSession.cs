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
internal sealed class ChatSession : IAsyncDisposable, IRunObserver, IResponseProgress, IUserClarification
{
    internal ChatSession(Action<string, string> detail, Func<string, CancellationToken, Task<string>> ask)
    {
        _detail = detail;
        _ask = ask;
    }

    internal IReadOnlyDictionary<string, string[]>? Servers => _mcp?.ConnectedServers;

    internal async Task ConnectAsync(string path, CancellationToken token)
    {
        var command = new Command(string.Empty, false, null, true, true) { McpConfigPath = path };
        using var host = Composition.Build(command);
        var next = await McpToolSession.OpenAsync(host.Services.GetRequiredService<IOptions<McpOptions>>(), token);
        var previous = _mcp;
        _mcp = next;
        if (previous is not null)
        {
            await previous.DisposeAsync();
        }
    }

    internal async Task<string> SendAsync(string text, string[] paths, CancellationToken token)
    {
        var command = new Command(text, false, null, true, true);
        using var host = Composition.BuildDesktop(command, services =>
        {
            services.AddSingleton<IRunObserver>(this);
            services.AddSingleton<IResponseProgress>(this);
        });
        host.Services.GetRequiredService<IStartupValidator>().Validate();
        List<Attachment> files = [];
        foreach (string path in paths)
        {
            token.ThrowIfCancellationRequested();
            files.Add(await AttachmentReader.LoadAsync(path, token));
            Detail("Файл", Path.GetFileName(path));
        }

        var task = AgentTask.ForChat(text, paths.Length == 0 ? _files : files, _previous);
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
    public void Detail(string name, string detail) => _detail(name, RunTrace.Clean(detail));

    /// <inheritdoc/>
    public void ModelStarted(int turn) => Detail("Модель", $"Шаг {turn}");

    /// <inheritdoc/>
    public void ModelFinished(ModelTurn response) => Detail("Ответ модели",
        response.Calls.IsEmpty ? "Готово" : $"Вызовов инструментов: {response.Calls.Length}");

    /// <inheritdoc/>
    public void ToolStarted(FunctionCall call) => Detail(call.Name, Preview(call.Arguments));

    /// <inheritdoc/>
    public void ToolFinished(ToolExecution result) =>
        Detail(result.Call.Name, result.Call.Name == ToolNames.ASK_USER && result.Error is null
            ? "Уточнение получено" : Preview(result.Error ?? result.Output));

    /// <inheritdoc/>
    public void CheckpointObserved(TaskCheckpoint checkpoint, int remainingTurns) =>
        Detail(checkpoint.Requirement, checkpoint.Evidence);

    private static string Preview(string value) =>
        value.Length <= MAX_PREVIEW_LENGTH ? value : value[..MAX_PREVIEW_LENGTH] + "…";

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => _mcp?.DisposeAsync() ?? ValueTask.CompletedTask;

    private const int MAX_PREVIEW_LENGTH = 600;
    private readonly Action<string, string> _detail;
    private readonly Func<string, CancellationToken, Task<string>> _ask;
    private ResponseId? _previous;
    private IReadOnlyList<Attachment> _files = [];
    private McpToolSession? _mcp;
}
