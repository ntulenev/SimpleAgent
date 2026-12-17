using SimpleAgent.Hosting;

namespace SimpleAgent.Terminal;

/// <summary>Renders scheduled task notifications on the CLI output streams.</summary>
internal sealed class ConsoleScheduleObserver : IScheduleObserver
{
    internal ConsoleScheduleObserver(TextWriter output, TextWriter errors)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        _output = output;
        _errors = errors;
    }

    /// <inheritdoc/>
    public void Started(string name, string? template) => _output.WriteLine($"Started {name} · template {template}");

    /// <inheritdoc/>
    public void ApprovalRequired(string name) => _output.WriteLine($"Approval required · task show {name}");

    /// <inheritdoc/>
    public void Finished(string name, WorkState state, int requests) =>
        _output.WriteLine($"{name} · {state} · {requests} requests");

    /// <inheritdoc/>
    public void Failed(string category) => _errors.WriteLine($"Worker stopped an attempt · {category}");

    private readonly TextWriter _output;
    private readonly TextWriter _errors;
}
