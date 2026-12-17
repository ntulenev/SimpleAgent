using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Logic;

/// <summary>Persists provider turns and tool receipts for a single recoverable research task.</summary>
public interface IRunJournal
{
    /// <summary>Acquires the checkpoint and validates the input and capability snapshot.</summary>
    /// <param name="task">The initial task before any model input is sent.</param>
    void Open(AgentTask task);

    /// <summary>Verifies any live provider identity before opening or replaying the checkpoint.</summary>
    /// <param name="task">The initial task before any model input is sent.</param>
    /// <param name="token">Cancels provider verification.</param>
    ValueTask OpenAsync(AgentTask task, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(task);
        token.ThrowIfCancellationRequested();
        Open(task);
        return ValueTask.CompletedTask;
    }

    /// <summary>Returns a completed turn at this position or prepares to append a fresh one.</summary>
    /// <param name="index">The zero-based position in the task history.</param>
    ModelTurn? Restore(int index);

    /// <summary>Persists the model response before dispatching any of its calls.</summary>
    /// <param name="turn">The complete provider response.</param>
    void Record(ModelTurn turn);

    /// <summary>Obtains an already completed outcome for this exact call on the current turn.</summary>
    /// <param name="call">The requested operation and its correlation ID.</param>
    ToolExecution? Result(FunctionCall call);

    /// <summary>Checks whether the recorded result represents a declined operation.</summary>
    /// <param name="call">The correlated operation under review.</param>
    bool WasDenied(FunctionCall call);

    /// <summary>Records intent before an operation with possible external effects.</summary>
    /// <param name="call">The operation about to run.</param>
    void BeginEffect(FunctionCall call);

    /// <summary>Persists a completed dispatch or a refusal before advancing the task.</summary>
    /// <param name="result">The correlated tool result.</param>
    /// <param name="denied">Whether the user declined the operation before dispatch.</param>
    void Record(ToolExecution result, bool denied);
}
