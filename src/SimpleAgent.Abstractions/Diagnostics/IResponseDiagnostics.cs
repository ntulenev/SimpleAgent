namespace SimpleAgent.OpenAI;

/// <summary>Receives transport diagnostics for clients that display an execution trace.</summary>
public interface IResponseDiagnostics
{
    /// <summary>Reports an observed diagnostic event.</summary>
    /// <param name="name">The event label.</param>
    /// <param name="description">The displayable metadata for the event.</param>
    void Trace(string name, string description);
}
