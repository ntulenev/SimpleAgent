using System.Collections.Immutable;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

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
    /// <param name="allowWebDocuments">Whether a web-enabled session can download public documents.</param>
    public AgentTask(string question, bool web, Attachment? attachment, bool answerOnly = false,
        bool exportReport = false, bool allowWebDocuments = true)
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

        if (attachment?.Archive is not null)
        {
            tools.Add(ToolNames.ARCHIVE_LIST);
            tools.Add(ToolNames.ARCHIVE_OPEN);
        }

        if (attachment?.Audio is not null)
        {
            tools.Add(ToolNames.TRANSCRIBE_AUDIO);
        }

        if (attachment?.Json is not null)
        {
            tools.Add(ToolNames.JSON_LIST);
        }

        if (attachment?.Word is not null)
        {
            tools.Add(ToolNames.DOCX_FIND);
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

        if (attachment?.Ocr is not null)
        {
            tools.Add(ToolNames.OCR_READ);
        }

        if (attachment is { Sheets.IsEmpty: false })
        {
            tools.Add(ToolNames.TABLE_LIST);
            tools.Add(ToolNames.TABLE_READ);
            tools.Add(ToolNames.TABLE_QUERY);
            tools.Add(ToolNames.TABLE_COMPARE);
            tools.Add(ToolNames.TABLE_JOIN);
            tools.Add(ToolNames.DATA_QUERY);
        }

        if (exportReport)
        {
            tools.Add(ToolNames.WRITE_REPORT);
        }

        if (web && allowWebDocuments)
        {
            tools.Add(ToolNames.OPEN_DOCUMENT);
            tools.Add(ToolNames.READ_WEB_PAGE);
            tools.Add(ToolNames.INTERACT_WEB_PAGE);
            tools.Add(ToolNames.READ_ARCHIVED_PAGE);
            tools.Add(ToolNames.ENTITY_LOOKUP);
            tools.Add(ToolNames.ENTITY_PATH);
        }

        if (attachment?.CanFindEvidence == true)
        {
            tools.Add(ToolNames.EVIDENCE_FIND);
        }

        tools.Add(ToolNames.UNIT_CONVERT);
        tools.Add(ToolNames.DATE_MATH);
        _tools = tools.ToImmutable();
    }

    /// <summary>Prepares a task for one model request within the run's turn budget.</summary>
    /// <param name="remainingTurns">The number of model requests available, including this one.</param>
    public AgentTask WithRemainingTurns(int remainingTurns)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(remainingTurns, 1);
        var turn = (AgentTask)MemberwiseClone();
        turn.RemainingTurns = remainingTurns;
        return turn;
    }

    /// <summary>Starts a desktop chat message with snapshots of its files and optional conversation context.</summary>
    /// <param name="question">The new user message.</param>
    /// <param name="files">The snapshots attached to this message.</param>
    /// <param name="previous">The last completed response in this chat session.</param>
    public static AgentTask ForChat(string question, IEnumerable<Attachment> files, ResponseId? previous)
    {
        var snapshots = files.ToImmutableArray();
        return ChatTask(question, snapshots, snapshots.FirstOrDefault(), previous);
    }

    /// <summary>Changes the active attachment for the next turn while preserving the conversation and tools.</summary>
    /// <param name="number">The one-based attachment number offered to the model.</param>
    public AgentTask SelectFile(int number)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(number, Files.Length);
        return ChatTask(Question, Files, Files[number - 1], PreviousResponse).WithExternalTools(ExternalTools.Values);
    }

    private static AgentTask ChatTask(string question, ImmutableArray<Attachment> files, Attachment? active,
        ResponseId? previous)
    {
        var task = new AgentTask(question, true, active) { IsChat = true, Files = files, PreviousResponse = previous };
        if (files.Length > 1)
        {
            task._tools = task._tools.Add(ToolNames.SELECT_ATTACHMENT);
        }

        return task;
    }

    /// <summary>Gets the attachments available to this chat message.</summary>
    public ImmutableArray<Attachment> Files { get; private init; } = [];
    /// <summary>Gets the last completed response for a follow-up chat message.</summary>
    public ResponseId? PreviousResponse { get; private init; }
    /// <summary>Gets whether this task is a conversational desktop message.</summary>
    public bool IsChat { get; private init; }

    /// <summary>Adds the external functions discovered for this run.</summary>
    /// <param name="definitions">The external functions and their input schemas.</param>
    public AgentTask WithExternalTools(IEnumerable<ExternalToolDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var external = definitions.ToImmutableDictionary(tool => tool.Name, StringComparer.Ordinal);
        if (external.Keys.Any(name => name == ToolNames.ASK_USER || Tools.Contains(name)))
        {
            throw new ArgumentException("External tools must have unique function names.", nameof(definitions));
        }

        var task = (AgentTask)MemberwiseClone();
        task.ExternalTools = task.ExternalTools.AddRange(external);
        task._tools = _tools.AddRange(external.Keys.Order(StringComparer.Ordinal));
        return task;
    }

    /// <summary>Sets whether the current model turn can ask the user a clarification question.</summary>
    /// <param name="enabled">Whether the run has a clarification channel and time for a reply.</param>
    public AgentTask WithUserClarification(bool enabled)
    {
        if (_tools.Contains(ToolNames.ASK_USER) == enabled)
        {
            return this;
        }

        var turn = (AgentTask)MemberwiseClone();
        turn._tools = enabled ? _tools.Add(ToolNames.ASK_USER) : _tools.Remove(ToolNames.ASK_USER);
        return turn;
    }

    /// <summary>Builds the next model turn with the readers for all opened documents.</summary>
    /// <param name="documents">The current task's document handles.</param>
    public AgentTask WithDocuments(DocumentCatalog documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        if (!documents.HasAttachedTables && (documents.Count == 0 || !Tools.Contains(ToolNames.OPEN_DOCUMENT)) &&
            (documents.MemberCount == 0 || Attachment?.Archive is null))
        {
            return this;
        }

        var turn = (AgentTask)MemberwiseClone();
        turn.Documents = documents;
        var tools = Tools.ToBuilder();
        if (!tools.Contains(ToolNames.PDF_SEARCH) && documents.HandlesFor(ToolNames.PDF_SEARCH, null).Length > 0)
        {
            tools.Add(ToolNames.PDF_SEARCH);
            tools.Add(ToolNames.PDF_READ_PAGE);
        }

        if (!tools.Contains(ToolNames.EVIDENCE_FIND) && documents.HandlesFor(ToolNames.EVIDENCE_FIND, null).Length > 0)
        {
            tools.Add(ToolNames.EVIDENCE_FIND);
        }

        if (!tools.Contains(ToolNames.JSON_LIST) && documents.HandlesFor(ToolNames.JSON_LIST, null).Length > 0)
        {
            tools.Add(ToolNames.JSON_LIST);
        }

        if (!tools.Contains(ToolNames.TABLE_LIST) && documents.HandlesFor(ToolNames.TABLE_LIST, null).Length > 0)
        {
            tools.Add(ToolNames.TABLE_LIST);
            tools.Add(ToolNames.TABLE_READ);
            tools.Add(ToolNames.TABLE_QUERY);
            tools.Add(ToolNames.TABLE_COMPARE);
            tools.Add(ToolNames.TABLE_JOIN);
            tools.Add(ToolNames.DATA_QUERY);
        }

        if (Attachment?.Archive is not null && documents.HandlesFor(ToolNames.READ_FILE, null).Length > 0)
        {
            tools.Add(ToolNames.READ_FILE);
        }

        turn._tools = tools.ToImmutable();
        return turn;
    }

    /// <summary>Gets the external functions available to the current model turn.</summary>
    public ImmutableDictionary<string, ExternalToolDefinition> ExternalTools { get; private set; } =
        ImmutableDictionary<string, ExternalToolDefinition>.Empty;

    /// <summary>Gets the catalog available to the current model turn.</summary>
    public DocumentCatalog? Documents { get; private set; }

    /// <summary>Gets the remaining model requests including this one, once the runner assigns a budget.</summary>
    public int? RemainingTurns { get; private set; }

    /// <summary>Gets whether this request is reserved for the final answer.</summary>
    public bool IsFinalTurn => RemainingTurns == 1;

    /// <summary>Gets whether the provider must return just the requested answer.</summary>
    public bool AnswerOnly { get; }

    /// <summary>Gets the user's original question.</summary>
    public string Question { get; }
    /// <summary>Gets the one document the user supplied.</summary>
    public Attachment? Attachment { get; }
    /// <summary>Gets the tool names used by both the provider and the trace.</summary>
    public ImmutableArray<string> Tools => IsFinalTurn ? [] : _tools;

    private ImmutableArray<string> _tools;
}
