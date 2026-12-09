using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Abstractions;

/// <summary>Observes the model and local tool lifecycle of a single run.</summary>
public interface IRunObserver
{
    /// <summary>Reports a model request about to start.</summary>
    /// <param name="turn">The one-based model turn.</param>
    void ModelStarted(int turn);

    /// <summary>Reports the completed model exchange.</summary>
    /// <param name="response">The completed turn.</param>
    void ModelFinished(ModelTurn response);

    /// <summary>Reports a local function about to execute.</summary>
    /// <param name="call">The pending function.</param>
    void ToolStarted(FunctionCall call);

    /// <summary>Reports a completed local function.</summary>
    /// <param name="result">The local outcome.</param>
    void ToolFinished(ToolExecution result);

    /// <summary>Reports a local evidence check and the available follow-up requests.</summary>
    /// <param name="checkpoint">The observed evidence or retry condition.</param>
    /// <param name="remainingTurns">The model requests still available after this tool batch.</param>
    void CheckpointObserved(TaskCheckpoint checkpoint, int remainingTurns) { }
}
