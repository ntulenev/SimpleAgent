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
    /// <param name="answerOnly">Whether the answer is used for exact-match evaluation.</param>
    /// <param name="exportReport">Whether the user supplied a report destination.</param>
    public AgentTask(string question, bool web, Attachment? attachment, bool answerOnly = false,
        bool exportReport = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        Question = question;
        AnswerOnly = answerOnly;
        Attachment = attachment;
        var tools = ImmutableArray.CreateBuilder<string>();
        if (web)
        {
            tools.Add(ToolNames.WEB);
        }

        tools.Add(ToolNames.CALCULATOR);
        if (attachment is { HasText: true })
        {
            tools.Add(ToolNames.READ_FILE);
        }

        if (attachment?.Audio is not null)
        {
            tools.Add(ToolNames.TRANSCRIBE_AUDIO);
        }

        if (attachment?.Pdf is not null)
        {
            tools.Add(ToolNames.PDF_SEARCH);
            tools.Add(ToolNames.PDF_READ_PAGE);
        }

        if (attachment?.Image is not null)
        {
            tools.Add(ToolNames.INSPECT_IMAGE);
        }

        if (attachment is { Sheets.IsEmpty: false })
        {
            tools.Add(ToolNames.TABLE_LIST);
            tools.Add(ToolNames.TABLE_READ);
            tools.Add(ToolNames.TABLE_QUERY);
        }

        if (exportReport)
        {
            tools.Add(ToolNames.WRITE_REPORT);
        }

        Tools = tools.ToImmutable();
    }

    /// <summary>Gets whether the provider must return just the requested answer.</summary>
    public bool AnswerOnly { get; }

    /// <summary>Gets the user's original question.</summary>
    public string Question { get; }
    /// <summary>Gets the one document the user supplied.</summary>
    public Attachment? Attachment { get; }
    /// <summary>Gets the tool names used by both the provider and the trace.</summary>
    public ImmutableArray<string> Tools { get; }
}
