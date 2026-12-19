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
        _tools = ToolAvailability.Initial(attachment, web, exportReport, allowWebDocuments);
    }

    /// <summary>Gets the requested answer prefix for a direct, three-line document report.</summary>
    public string? ReportPrefix { get; private set; }

    /// <summary>Enables separate answer and citation fields for a supported Single request.</summary>
    public AgentTask WithDirectReport()
    {
        if (HostValidatesEvidence || ExtractFacts || AnswerOnly || PreviousReviewedAnswer is not null
            || RecordReport.Label(this) is not { } prefix)
        {
            return this;
        }
        var copy = (AgentTask)MemberwiseClone();
        copy.ReportPrefix = prefix;
        return copy;
    }

    /// <summary>Gets the requested strategy or null for the host default.</summary>
    public ResearchMode? Mode { get; private set; }

    /// <summary>Requests a strategy without changing the original task.</summary>
    /// <param name="mode">The mode chosen by the user.</param>
    public AgentTask WithMode(ResearchMode mode)
    {
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }
        var copy = (AgentTask)MemberwiseClone();
        copy.Mode = mode;
        return copy;
    }

    /// <summary>Prepares a task for one model request within the run's turn budget.</summary>
    /// <param name="remainingTurns">The number of model requests available, including this one.</param>
    public AgentTask WithRemainingTurns(int remainingTurns) =>
        WithTurnBudget(remainingTurns, CompletedTurns, PendingChecks);

    /// <summary>Snapshots the remaining requests and unresolved local checks for one model turn.</summary>
    /// <param name="remainingTurns">The remaining model requests, including this one.</param>
    /// <param name="completedTurns">Number of completed model requests in this task.</param>
    /// <param name="pendingChecks">Number of distinct unmet evidence requirements in this run.</param>
    public AgentTask WithTurnBudget(int remainingTurns, int completedTurns, int pendingChecks)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(remainingTurns, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(completedTurns);
        ArgumentOutOfRangeException.ThrowIfNegative(pendingChecks);
        var turn = (AgentTask)MemberwiseClone();
        turn.RemainingTurns = remainingTurns;
        turn.CompletedTurns = completedTurns;
        turn.PendingChecks = pendingChecks;
        return turn;
    }

    /// <summary>Delegates citation checks to a host that validates saved observations across steps.</summary>
    public AgentTask WithHostValidation()
    {
        var copy = (AgentTask)MemberwiseClone();
        copy.HostValidatesEvidence = true;
        return copy;
    }

    /// <summary>Gets whether the host will validate citations against prior steps.</summary>
    public bool HostValidatesEvidence { get; private set; }

    /// <summary>Указывает, что формат результата задаётся фоновой задачей.</summary>
    public bool IsBackgroundStep { get; private set; }

    /// <summary>Сохраняет доступ к файлам и инструментам без оформления ответа для чата.</summary>
    public AgentTask ForBackgroundStep()
    {
        var copy = (AgentTask)MemberwiseClone();
        copy.IsBackgroundStep = true;
        return copy;
    }

    /// <summary>Creates a document-only lookup with a separate response contract.</summary>
    /// <param name="question">The extraction instruction for the selected document.</param>
    /// <param name="file">The only approved document for this lookup.</param>
    public static AgentTask ForExtraction(string question, Attachment file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var task = new AgentTask(question, false, file, allowWebDocuments: false)
        {
            IsChat = true,
            Files = [file],
            ExtractFacts = true
        };
        return task.RestrictTools(name => name is not
            (ToolNames.CALCULATOR or ToolNames.UNIT_CONVERT or ToolNames.DATE_MATH), null);
    }

    /// <summary>Gets whether this request extracts cited passages for a later step.</summary>
    public bool ExtractFacts { get; private init; }

    /// <summary>Starts a desktop chat message with snapshots of its files and optional conversation context.</summary>
    /// <param name="question">The new user message.</param>
    /// <param name="files">The snapshots attached to this message.</param>
    /// <param name="previous">The last completed response in this chat session.</param>
    public static AgentTask ForChat(string question, IEnumerable<Attachment> files, ResponseId? previous)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(question);
        var snapshots = files.ToImmutableArray();
        return ChatTask(question, snapshots, snapshots.FirstOrDefault(), previous);
    }

    /// <summary>Attaches explicitly reviewed project context to this question.</summary>
    /// <param name="text">User-approved reference text without tool permissions.</param>
    public AgentTask WithProjectMemory(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (!IsChat)
        {
            throw new InvalidOperationException("Project memory requires a chat.");
        }
        var copy = (AgentTask)MemberwiseClone();
        copy.ProjectMemory = text;
        return copy;
    }

    /// <summary>Gets the project reference approved for this question.</summary>
    public string? ProjectMemory { get; private set; }

    /// <summary>Adds recent visible messages as reference text to a new provider conversation.</summary>
    /// <param name="text">Local conversation excerpts without tool state or credentials.</param>
    public AgentTask WithRestoredChat(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (!IsChat || PreviousResponse is not null)
        {
            throw new InvalidOperationException("Restoring local context requires a fresh chat.");
        }
        var copy = (AgentTask)MemberwiseClone();
        copy.RestoredChat = text;
        return copy;
    }

    /// <summary>Gets local context for the first question after opening a saved chat.</summary>
    public string? RestoredChat { get; private set; }

    /// <summary>Attaches the answer shown in chat when it differed from the worker conversation.</summary>
    /// <param name="answer">The reviewed answer visible to the user on the previous turn.</param>
    public AgentTask WithPreviousReview(string answer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(answer);
        if (!IsChat || PreviousResponse is null)
        {
            throw new InvalidOperationException("A previous review requires a chat continuation.");
        }
        var copy = (AgentTask)MemberwiseClone();
        copy.PreviousReviewedAnswer = answer;
        return copy;
    }

    /// <summary>Gets the displayed correction associated with the previous response ID.</summary>
    public string? PreviousReviewedAnswer { get; private set; }

    /// <summary>Retrieves untrusted passages from documents already available in this chat.</summary>
    /// <param name="knowledge">The explicitly activated knowledge base.</param>
    /// <param name="token">Cancels retrieval before inference.</param>
    public AgentTask WithKnowledge(KnowledgeBase knowledge, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        if (!IsChat || !knowledge.Documents.All(Files.Contains))
        {
            throw new InvalidOperationException("Knowledge documents must belong to this chat.");
        }
        var copy = (AgentTask)MemberwiseClone();
        copy.Passages = knowledge.Search(Question, token);
        return copy;
    }

    /// <summary>Attaches verified index matches from the documents selected for this question.</summary>
    /// <param name="passages">Literal excerpts with their original document locations.</param>
    /// <param name="token">Cancels source verification.</param>
    public AgentTask WithPassages(IEnumerable<KnowledgePassage> passages, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(passages);
        token.ThrowIfCancellationRequested();
        var selected = passages.ToImmutableArray();
        if (!IsChat || selected.Any(item => item is null))
        {
            throw new InvalidOperationException("Passages require a chat with matching documents.");
        }
        foreach (var group in selected.GroupBy(item => item.Document))
        {
            var file = Files.SingleOrDefault(item => item.Name == group.Key);
            if (file is null || group.Any(hit => !KnowledgeBase.Split(file, token).Any(chunk => chunk.Contains(hit))))
            {
                throw new InvalidOperationException("A passage no longer matches its source.");
            }
        }
        var copy = (AgentTask)MemberwiseClone();
        copy.Passages = selected;
        return copy;
    }

    /// <summary>Gets the matching excerpts included as reference data on the initial turn.</summary>
    public ImmutableArray<KnowledgePassage> Passages { get; private set; } = [];

    /// <summary>Copies the task with explicit guidance while retaining all existing tool permissions.</summary>
    /// <param name="instructions">The selected skill instructions.</param>
    public AgentTask WithSkill(string instructions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instructions);
        var copy = (AgentTask)MemberwiseClone();
        copy.SkillInstructions = instructions;
        return copy;
    }

    /// <summary>Gets optional guidance for the research worker.</summary>
    public string? SkillInstructions { get; private set; }

    /// <summary>Changes the active attachment for the next turn while preserving the conversation and tools.</summary>
    /// <param name="number">The one-based attachment number offered to the model.</param>
    public AgentTask SelectFile(int number)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(number, Files.Length);
        var selected = ChatTask(Question, Files, Files[number - 1], PreviousResponse);
        selected.ReportPrefix = ReportPrefix;
        selected.Mode = Mode;
        selected.HostValidatesEvidence = HostValidatesEvidence;
        selected.IsBackgroundStep = IsBackgroundStep;
        selected.PreviousReviewedAnswer = PreviousReviewedAnswer;
        selected.RestoredChat = RestoredChat;
        selected._ceiling = _ceiling;
        selected.ProjectMemory = ProjectMemory;
        selected.SkillInstructions = SkillInstructions;
        selected.Passages = Passages;
        if (OffersBuiltInTool(ToolNames.LIBRARY_SEARCH))
        {
            selected = selected.WithLibrarySearch();
        }
        return selected.WithExternalBindings(ExternalTools);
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
    public ResponseId? PreviousResponse { get; private set; }

    /// <summary>Resumes a provider conversation while keeping this task's tools and file permissions.</summary>
    /// <param name="previous">The last completed response from the named conversation.</param>
    public AgentTask Resume(ResponseId previous)
    {
        ArgumentNullException.ThrowIfNull(previous);
        var task = (AgentTask)MemberwiseClone();
        task.PreviousResponse = previous;
        task.PreviousReviewedAnswer = null;
        task.RestoredChat = null;
        task.ProjectMemory = null;
        return task;
    }
    /// <summary>Gets whether this task is a conversational desktop message.</summary>
    public bool IsChat { get; private init; }

    /// <summary>Preserves the citation format when a later turn cannot request more tools.</summary>
    public bool UsesIndexedLibrary { get; private set; }

    /// <summary>Offers retrieval only for an explicitly prepared indexed chat.</summary>
    public AgentTask WithLibrarySearch()
    {
        if (!IsChat || ExternalTools.ContainsKey(ToolNames.LIBRARY_SEARCH)
            || ExternalTools.ContainsKey(ToolNames.LIBRARY_READ)
            || ExternalTools.ContainsKey(ToolNames.LIBRARY_FOLLOW)
            || ExternalTools.ContainsKey(ToolNames.LIBRARY_VERIFY))
        {
            throw new InvalidOperationException("Library search requires an indexed chat.");
        }
        var copy = (AgentTask)MemberwiseClone();
        copy.UsesIndexedLibrary = true;
        if (!copy._tools.Contains(ToolNames.LIBRARY_SEARCH))
        {
            copy._tools = copy._tools.Add(ToolNames.LIBRARY_SEARCH)
                .Add(ToolNames.LIBRARY_READ)
                .Add(ToolNames.LIBRARY_FOLLOW)
                .Add(ToolNames.LIBRARY_VERIFY);
        }
        return copy;
    }

    /// <summary>Adds the external functions discovered for this run.</summary>
    /// <param name="definitions">The external functions and their input schemas.</param>
    public AgentTask WithExternalTools(IEnumerable<ExternalToolDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var external = definitions.ToImmutableDictionary(tool => tool.Name, StringComparer.Ordinal);
        if (external.Keys.Any(name => name == ToolNames.ASK_USER || _tools.Contains(name)))
        {
            throw new ArgumentException("External tools must have unique function names.", nameof(definitions));
        }

        return WithExternalBindings(ExternalTools.AddRange(external));
    }

    internal AgentTask WithToolCeiling(ImmutableHashSet<string> allowed, int remaining)
    {
        ArgumentNullException.ThrowIfNull(allowed);
        var task = RestrictTools(allowed.Contains, remaining);
        task._ceiling = remaining == 0 ? [] : _ceiling?.Intersect(allowed) ?? allowed;
        return task;
    }

    /// <summary>Applies an additional filter to the current turn without granting new capabilities.</summary>
    /// <param name="allowed">A predicate that retains an already available tool.</param>
    /// <param name="remaining">The remaining dispatch allowance shared with hosted searches.</param>
    public AgentTask RestrictTools(Func<string, bool> allowed, int? remaining)
    {
        ArgumentNullException.ThrowIfNull(allowed);
        if (remaining < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(remaining));
        }
        var turn = (AgentTask)MemberwiseClone();
        turn.RemainingToolCalls = remaining;
        turn._tools = remaining == 0 ? [] : Tools.Where(allowed).ToImmutableArray();
        turn.ExternalTools = ExternalTools.RemoveRange(ExternalTools.Keys.Except(turn._tools));
        return turn;
    }

    /// <summary>Gets the remaining combined hosted and local tool allowance, when limited.</summary>
    public int? RemainingToolCalls { get; private set; }

    /// <summary>Narrows the external permissions for a single request without changing the source task.</summary>
    /// <param name="names">The subset of currently available external tools to retain.</param>
    public AgentTask RestrictExternalTools(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var selected = names.ToImmutableHashSet(StringComparer.Ordinal);
        if (!selected.IsSubsetOf(ExternalTools.Keys))
        {
            throw new ArgumentException("Cannot grant an unregistered external tool.", nameof(names));
        }
        var turn = (AgentTask)MemberwiseClone();
        turn.ExternalTools = ExternalTools.RemoveRange(ExternalTools.Keys.Except(selected));
        turn._tools = _tools.RemoveAll(name => ExternalTools.ContainsKey(name) && !selected.Contains(name));
        return turn;
    }

    private AgentTask WithExternalBindings(ImmutableDictionary<string, ExternalToolDefinition> external)
    {
        if (external.IsEmpty)
        {
            return this;
        }

        // A newly selected attachment can enable a reader whose name already belongs to this session.
        var task = (AgentTask)MemberwiseClone();
        task.ExternalTools = external;
        task._tools = _tools.RemoveAll(external.ContainsKey).AddRange(external.Keys.Order(StringComparer.Ordinal));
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
        if (!documents.HasAttachedPdfs && !documents.HasAttachedTables && !documents.HasAttachedText
            && (documents.Count == 0 || !OffersBuiltInTool(ToolNames.OPEN_DOCUMENT)) &&
            (documents.MemberCount == 0 || Attachment?.Archive is null))
        {
            return this;
        }

        var turn = (AgentTask)MemberwiseClone();
        turn.Documents = documents;
        var builtIns = ExternalTools.IsEmpty ? Tools : Tools.RemoveAll(ExternalTools.ContainsKey);
        turn._tools = ToolAvailability.WithDocuments(builtIns, Attachment, documents);
        if (documents.HasAttachedPdfs && Files.All(file => file is { Pdf: not null, Ocr: null, Image: null }))
        {
            turn._tools = turn._tools.Remove(ToolNames.SELECT_ATTACHMENT);
        }
        return turn.WithExternalBindings(ExternalTools);
    }

    /// <summary>Checks whether the turn offers a built-in operation under this name.</summary>
    /// <param name="name">The exact tool name to check.</param>
    public bool OffersBuiltInTool(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Tools.Contains(name) && !ExternalTools.ContainsKey(name);
    }

    /// <summary>Gets the number of new members that can still be opened across this task's archives.</summary>
    public int RemainingArchiveSlots => DocumentCatalog.MAX_OPEN_MEMBERS - (Documents?.MemberCount ?? 0);

    /// <summary>Gets whether this turn can query tables across more than one document.</summary>
    public bool CanQueryAcrossFiles => OffersBuiltInTool(ToolNames.DATA_QUERY) &&
        Documents?.HandlesFor(ToolNames.DATA_QUERY, Attachment).Length > 1;

    /// <summary>Prefers one choice at a time when speculative opens could exhaust the task's archive budget.</summary>
    public bool PreferSequentialOpens =>
        OffersBuiltInTool(ToolNames.ARCHIVE_OPEN) && Attachment?.Archive is { } archive &&
        RemainingArchiveSlots > 0 && RemainingTurns > RemainingArchiveSlots + RESERVED_TURNS &&
        archive.Members.Count(member => member.CanOpen && Documents?.FindMember(member, archive) is null)
            > RemainingArchiveSlots;

    /// <summary>Gets the external functions available to the current model turn.</summary>
    public ImmutableDictionary<string, ExternalToolDefinition> ExternalTools { get; private set; } =
        ImmutableDictionary<string, ExternalToolDefinition>.Empty;

    /// <summary>Gets the catalog available to the current model turn.</summary>
    public DocumentCatalog? Documents { get; private set; }

    /// <summary>Gets the remaining model requests including this one, once the runner assigns a budget.</summary>
    public int? RemainingTurns { get; private set; }

    /// <summary>Gets the number of earlier model turns in this task, including recovery attempts.</summary>
    public int CompletedTurns { get; private set; }

    /// <summary>Gets the number of earlier checkpoint mismatches still awaiting a successful check.</summary>
    public int PendingChecks { get; private set; }

    /// <summary>Gets whether this request is reserved for the final answer.</summary>
    public bool IsFinalTurn => RemainingTurns == 1;

    /// <summary>Gets whether the provider must return just the requested answer.</summary>
    public bool AnswerOnly { get; }

    /// <summary>Gets the user's original question.</summary>
    public string Question { get; }
    /// <summary>Gets the one document the user supplied.</summary>
    public Attachment? Attachment { get; }
    /// <summary>Gets the tool names used by both the provider and the trace.</summary>
    public ImmutableArray<string> Tools => IsFinalTurn ? []
        : _ceiling is null ? _tools : [.. _tools.Where(_ceiling.Contains)];

    private const int RESERVED_TURNS = 2; // One processing turn and the final answer.
    private ImmutableHashSet<string>? _ceiling;
    private ImmutableArray<string> _tools;
}
