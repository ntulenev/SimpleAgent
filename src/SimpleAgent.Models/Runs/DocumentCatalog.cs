using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Models.Runs;

/// <summary>Keeps downloaded documents and their handles within one task.</summary>
public sealed class DocumentCatalog
{
    /// <summary>Creates an empty task-local document catalog.</summary>
    public DocumentCatalog() : this([], [])
    {
    }

    private DocumentCatalog(Dictionary<DocumentHandle, WebDocument> files, Dictionary<Uri, DocumentHandle> handles)
    {
        _files = files;
        _handles = handles;
    }

    internal DocumentCatalog Snapshot() => new(new(_files), new(_handles));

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
        bool pdf = name is ToolNames.PDF_SEARCH or ToolNames.PDF_READ_PAGE;
        bool table = name is ToolNames.TABLE_LIST or ToolNames.TABLE_READ or ToolNames.TABLE_QUERY
            or ToolNames.TABLE_COMPARE;
        bool Matches(Attachment? file) => pdf && file?.Pdf is not null || table && file is { Sheets.IsEmpty: false };
        var web = _files.Where(pair => Matches(pair.Value.File)).Select(pair => pair.Key);
        return Matches(local) ? [DocumentHandle.Local, .. web] : [.. web];
    }

    /// <summary>Gets the number of unique downloaded documents.</summary>
    public int Count => _files.Count;
    /// <summary>Maximum distinct documents retained during one task.</summary>
    public const int MAX_DOCUMENTS = 3;
    /// <summary>The handle reserved for the command-line attachment.</summary>
    public const string LOCAL_HANDLE = DocumentHandle.LOCAL_NAME;
    private readonly Dictionary<DocumentHandle, WebDocument> _files;
    private readonly Dictionary<Uri, DocumentHandle> _handles;
}
