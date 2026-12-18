using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Logic;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using Xunit;

namespace SimpleAgent.Tests;

internal sealed class Scenario : IModelClient, ILocalTools, IRunObserver
{
    internal Scenario(params ModelTurn[] responses) => _responses = responses;

    internal IAgentRunner CreateRunner(int limit, ILocalTools? tools = null, long? maxTokens = null) =>
        TestAgentFactory.Create(this, tools ?? this, this,
            Options.Create(new RunOptions { MaxTurns = limit, MaxTokens = maxTokens }),
            new RecordingLogger<AgentRunner>());

    public Task<ModelTurn> SendAsync(AgentTask task, ToolContinuation? continuation, CancellationToken token)
    {
        Turns.Add(continuation);
        return Task.FromResult(_responses[Turns.Count - 1]);
    }

    public ToolExecution Execute(FunctionCall call, Attachment? attachment) =>
        ToolExecution.FromText(call, attachment!.Content);

    public void ModelStarted(int turn) => Events.Add($"turn {turn}");
    public void ModelFinished(ModelTurn response) => Events.Add(response.Id.Value);
    public void ToolStarted(FunctionCall call) => Events.Add($"start {call.Id.Value}");

    public void ToolFinished(ToolExecution result)
    {
        Events.Add($"end {result.Call.Id.Value}");
        AfterTool?.Invoke();
    }

    internal List<ToolContinuation?> Turns { get; } = [];
    internal List<string> Events { get; } = [];
    internal Action? AfterTool { get; set; }
    private readonly ModelTurn[] _responses;
}
