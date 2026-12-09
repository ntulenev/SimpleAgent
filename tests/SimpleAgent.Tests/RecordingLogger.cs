using Microsoft.Extensions.Logging;

namespace SimpleAgent.Tests;

internal sealed class RecordingLogger<TCategory> : ILogger<TCategory>
{
    public IDisposable? BeginScope<T>(T state) where T : notnull => null;
    public bool IsEnabled(LogLevel level) => true;
    public void Log<T>(LogLevel level, EventId id, T state, Exception? ex, Func<T, Exception?, string> format) =>
        Messages.Add(format(state, ex));

    public List<string> Messages { get; } = [];
}
