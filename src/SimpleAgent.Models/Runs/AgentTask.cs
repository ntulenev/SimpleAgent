using System.Collections.Immutable;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Models.Runs;

/// <summary>A user's question and the tools permitted for this session.</summary>
public sealed class AgentTask
{
    /// <summary>Builds a task and its available tool set from explicit user choices.</summary>
    /// <param name="question">The nonblank task text.</param>
    /// <param name="web">Whether the provider may search the web.</param>
    /// <param name="attachment">The optional document snapshot.</param>
    public AgentTask(string question, bool web, Attachment? attachment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        Question = question;
        Attachment = attachment;
        var tools = ImmutableArray.CreateBuilder<string>();
        if (web)
        {
            tools.Add(ToolNames.WEB);
        }

        tools.Add(ToolNames.CALCULATOR);
        if (attachment is not null)
        {
            tools.Add(ToolNames.READ_FILE);
        }

        Tools = tools.ToImmutable();
    }

    /// <summary>Gets the user's original question.</summary>
    public string Question { get; }
    /// <summary>Gets the one document the user supplied.</summary>
    public Attachment? Attachment { get; }
    /// <summary>Gets the tool names used by both the provider and the trace.</summary>
    public ImmutableArray<string> Tools { get; }
}
