namespace SimpleAgent.Abstractions;

/// <summary>Publishes a Markdown report at the destination selected by the user.</summary>
public interface IReportWriter
{
    /// <summary>Writes the report once and returns a receipt after publication.</summary>
    /// <param name="markdown">The final Markdown body.</param>
    string Write(string markdown);
}
