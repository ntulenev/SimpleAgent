using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Models.Runs;

/// <summary>Keeps opened web documents and ZIP members within one task.</summary>
public sealed class DocumentCatalog
{
    /// <summary>Creates an empty task-local document catalog.</summary>
    public DocumentCatalog() : this([], [], [], [])
    {
    }

    private DocumentCatalog(Dictionary<DocumentHandle, WebDocument> files, Dictionary<Uri, DocumentHandle> handles,
        Dictionary<DocumentHandle, Attachment> members, Dictionary<(ArchiveBundle?, string), DocumentHandle> memberKeys)
    {
        _files = files;
        _handles = handles;
        _members = members;
        _memberKeys = memberKeys;
    }

    internal DocumentCatalog Snapshot(IReadOnlyList<Attachment> attachments)
    {
        var snapshot = new DocumentCatalog(new(_files), new(_handles), new(_members), new(_memberKeys));
        if (attachments.Count > 1)
        {
            for (int index = 0; index < attachments.Count; index++)
            {
                if (attachments[index].Pdf is not null)
                {
                    snapshot._attachedPdfs.Add(DocumentHandle.ForAttachment(index + 1), attachments[index]);
                }
                if (attachments[index].HasText)
                {
                    snapshot._attachedText.Add(DocumentHandle.ForAttachment(index + 1), attachments[index]);
                }
                if (!attachments[index].Sheets.IsEmpty)
                {
                    snapshot._attachedTables.Add(DocumentHandle.ForAttachment(index + 1), attachments[index]);
                }
            }
        }
        return snapshot;
    }

    /// <summary>Finds a previously downloaded document by its requested or final URL.</summary>
    /// <param name="url">The address without a fragment.</param>
    public string? Find(Uri url) => FindHandle(url)?.Value;

    /// <summary>Looks up the task-local identifier of a previously downloaded document.</summary>
    /// <param name="url">The original or final address.</param>
    public DocumentHandle? FindHandle(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return _handles.GetValueOrDefault(url);
    }

    /// <summary>Stores the parsed document once and returns its stable tool handle.</summary>
    /// <param name="requested">The normalized URL the agent opened.</param>
    /// <param name="document">The validated download and its final address.</param>
    public string Add(Uri requested, WebDocument document) => Register(requested, document).Value;

    /// <summary>Registers a download and its final URL under the same typed identifier.</summary>
    /// <param name="requested">The original address requested by the caller.</param>
    /// <param name="document">The validated download.</param>
    public DocumentHandle Register(Uri requested, WebDocument document)
    {
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentNullException.ThrowIfNull(document);
        if (FindHandle(requested) is { } existing)
        {
            return existing;
        }

        var handle = FindHandle(document.Source);
        if (handle is null)
        {
            if (_files.Count >= MAX_DOCUMENTS)
            {
                throw new InvalidOperationException("The task's web document limit has been reached.");
            }

            handle = DocumentHandle.ForWebDocument(_files.Count + 1);
            _files.Add(handle, document);
        }

        _handles[requested] = _handles[document.Source] = handle;
        return handle;
    }

    /// <summary>Returns the evidence associated with an opened handle.</summary>
    /// <param name="handle">The handle returned to the model.</param>
    public WebDocument Get(string handle) => Resolve(DocumentHandle.Parse(handle));

    /// <summary>Resolves a web handle in this task's catalog.</summary>
    /// <param name="handle">The identifier of an opened web document.</param>
    public WebDocument Resolve(DocumentHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        return _files.TryGetValue(handle, out var document) ? document :
            throw new FormatException("Unknown web document handle.");
    }

    /// <summary>Finds the stable handle of an already decoded archive member.</summary>
    /// <param name="member">The selected directory entry.</param>
    public DocumentHandle? FindMember(ArchiveMember member)
        => FindMember(member, null);

    /// <summary>Finds an entry within the archive that owns it.</summary>
    /// <param name="member">The selected directory entry.</param>
    /// <param name="archive">The archive snapshot when multiple attachments are available.</param>
    public DocumentHandle? FindMember(ArchiveMember member, ArchiveBundle? archive)
    {
        ArgumentNullException.ThrowIfNull(member);
        return archive is null
            ? _members.FirstOrDefault(pair => pair.Value.Name == member.Path).Key
            : _memberKeys.GetValueOrDefault((archive, member.Path));
    }

    /// <summary>Retains the decoded archive member and assigns it a task-local handle.</summary>
    /// <param name="member">The source directory entry.</param>
    /// <param name="file">The decoded member with its exact archive path.</param>
    public DocumentHandle RegisterMember(ArchiveMember member, Attachment file)
        => RegisterMember(member, file, null);

    /// <summary>Assigns a handle to an entry scoped to its source archive.</summary>
    /// <param name="member">The selected directory entry.</param>
    /// <param name="file">The decoded member.</param>
    /// <param name="archive">The source archive snapshot.</param>
    public DocumentHandle RegisterMember(ArchiveMember member, Attachment file, ArchiveBundle? archive)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(file);
        bool readable = member.Extension switch
        {
            ".txt" or ".md" => file.HasText && file.Sheets.IsEmpty,
            ".json" => file.Json is not null,
            ".pdf" => file.Pdf is not null,
            ".csv" or ".xlsx" => !file.Sheets.IsEmpty,
            _ => false
        };
        if (!readable || file.Name != member.Path)
        {
            throw new ArgumentException("Expected a readable attachment for the selected ZIP member.");
        }

        if (FindMember(member, archive) is { } existing)
        {
            return existing;
        }

        if (MemberCount >= MAX_OPEN_MEMBERS)
        {
            throw new InvalidOperationException("The six-member ZIP limit has been reached.");
        }

        var handle = DocumentHandle.ForArchiveMember(MemberCount + 1);
        _members.Add(handle, file);
        _memberKeys.Add((archive, member.Path), handle);
        return handle;
    }

    /// <summary>Resolves an opened archive member or web document to its parsed snapshot.</summary>
    /// <param name="handle">The document identifier visible to this turn.</param>
    public Attachment ResolveFile(DocumentHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        if (handle.IsAttachment)
        {
            return _attachedPdfs.GetValueOrDefault(handle)
                ?? _attachedTables.GetValueOrDefault(handle) ?? _attachedText.GetValueOrDefault(handle)
                ?? throw new FormatException("Unknown attachment handle.");
        }
        return handle.IsArchiveMember
            ? _members.GetValueOrDefault(handle) ?? throw new FormatException("Unknown ZIP member handle.")
            : Resolve(handle).File;
    }

    /// <summary>Searches every eligible document visible to the current turn, including the local attachment.</summary>
    /// <param name="query">The literal phrase or identifier to find.</param>
    /// <param name="local">The original task attachment.</param>
    /// <param name="token">Cancellation of the agent task.</param>
    public EvidenceSearchResult FindEvidence(string query, Attachment? local, CancellationToken token)
    {
        var sources = HandlesFor(ToolNames.EVIDENCE_FIND, local).Select(handle =>
            (handle, handle == DocumentHandle.Local ? local! : ResolveFile(handle)));
        return EvidenceSearchResult.Find(query, sources, token);
    }

    /// <summary>Lists the handles a PDF or table function can operate on.</summary>
    /// <param name="name">The PDF or table tool name.</param>
    /// <param name="local">The original local attachment, if any.</param>
    public string[] Handles(string name, Attachment? local) =>
        HandlesFor(name, local).Select(handle => handle.Value).ToArray();

    /// <summary>Returns the identifiers of attachments readable by the requested tool.</summary>
    /// <param name="name">The PDF or table tool name.</param>
    /// <param name="local">The optional local attachment.</param>
    public DocumentHandle[] HandlesFor(string name, Attachment? local)
    {
        ArgumentNullException.ThrowIfNull(name);
        bool pdf = name is ToolNames.PDF_SEARCH or ToolNames.PDF_READ_PAGE;
        bool table = name is ToolNames.TABLE_LIST or ToolNames.TABLE_READ or ToolNames.TABLE_QUERY
            or ToolNames.TABLE_COMPARE or ToolNames.TABLE_JOIN or ToolNames.DATA_QUERY;
        bool Matches(Attachment? file) => pdf && file?.Pdf is not null || table && file is { Sheets.IsEmpty: false } ||
            name == ToolNames.JSON_LIST && file?.Json is not null ||
            name == ToolNames.EVIDENCE_FIND && file?.CanFindEvidence == true;
        var web = _files.Where(pair => Matches(pair.Value.File)).Select(pair => pair.Key);
        var members = _members.Where(pair => Matches(pair.Value) ||
            name == ToolNames.READ_FILE && pair.Value is { HasText: true } &&
            (pair.Value.Sheets.IsEmpty || pair.Value.Json is not null)).Select(p => p.Key);
        if (name == ToolNames.READ_FILE && local?.HasText == true && HasAttachedText)
        {
            return [.. _attachedText.Keys];
        }
        if (HasAttachedPdfs && (pdf || name == ToolNames.EVIDENCE_FIND))
        {
            if (!pdf && local is { CanFindEvidence: true, Pdf: null })
            {
                return [DocumentHandle.Local, .. _attachedPdfs.Keys, .. web, .. members];
            }
            return [.. _attachedPdfs.Keys, .. web, .. members];
        }
        if (table && HasAttachedTables)
        {
            return [.. _attachedTables.Keys, .. web, .. members];
        }
        return Matches(local) || name == ToolNames.READ_FILE && local?.HasText == true
            ? [DocumentHandle.Local, .. web, .. members] : [.. web, .. members];
    }

    /// <summary>Gets the number of unique downloaded documents.</summary>
    public int Count => _files.Count;
    /// <summary>Gets the number of opened ZIP members.</summary>
    public int MemberCount => _members.Count;
    internal bool HasAttachedPdfs => _attachedPdfs.Count > 0;
    internal bool HasAttachedText => _attachedText.Count > 0;
    internal bool HasAttachedTables => _attachedTables.Count > 0;
    /// <summary>The maximum number of distinct ZIP members retained by one task.</summary>
    public const int MAX_OPEN_MEMBERS = 6;
    /// <summary>Maximum distinct web documents retained during one task.</summary>
    public const int MAX_DOCUMENTS = 3;
    /// <summary>The handle reserved for the command-line attachment.</summary>
    public const string LOCAL_HANDLE = DocumentHandle.LOCAL_NAME;
    private readonly Dictionary<DocumentHandle, WebDocument> _files;
    private readonly Dictionary<Uri, DocumentHandle> _handles;
    private readonly Dictionary<DocumentHandle, Attachment> _members;
    private readonly Dictionary<DocumentHandle, Attachment> _attachedText = [];
    private readonly Dictionary<DocumentHandle, Attachment> _attachedPdfs = [];
    private readonly Dictionary<DocumentHandle, Attachment> _attachedTables = [];
    private readonly Dictionary<(ArchiveBundle?, string), DocumentHandle> _memberKeys;
}
