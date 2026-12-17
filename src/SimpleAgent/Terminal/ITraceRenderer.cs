namespace SimpleAgent.Terminal;

/// <summary>Renders a single recorded or live event on the configured console.</summary>
internal interface ITraceRenderer
{
    /// <summary>Displays the visible fields of the supplied event.</summary>
    /// <param name="entry">The recorded event.</param>
    /// <param name="mode">The selected console mode.</param>
    void Render(TraceEntry entry, TraceMode mode);
}
