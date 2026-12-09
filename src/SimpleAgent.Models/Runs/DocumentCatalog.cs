using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Models.Runs;

/// <summary>Keeps downloaded documents and their handles within one task.</summary>
public sealed class DocumentCatalog
{
    /// <summary>Finds a previously downloaded document by its requested or final URL.</summary>
    /// <param name="url">The address without a fragment.</param>
    public string? Find(Uri url) => _handles.GetValueOrDefault(url);

    /// <summary>Stores the parsed document once and returns its stable tool handle.</summary>
    /// <param name="requested">The normalized URL the agent opened.</param>
    /// <param name="document">The validated download and its final address.</param>
    public string Add(Uri requested, WebDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (Find(requested) is { } existing)
        {
            return existing;
        }

        string? handle = Find(document.Source);
        if (handle is null)
        {
            if (_files.Count >= MAX_DOCUMENTS)
            {
                throw new InvalidOperationException("The task's web document limit has been reached.");
            }

            handle = $"web{_files.Count + 1}";
            _files.Add(handle, document);
        }

        _handles[requested] = _handles[document.Source] = handle;
        return handle;
    }

    /// <summary>Returns the evidence associated with an opened handle.</summary>
    /// <param name="handle">The handle returned to the model.</param>
    public WebDocument Get(string handle) => _files.TryGetValue(handle, out var document) ? document :
        throw new FormatException("Unknown web document handle.");

    /// <summary>Lists the handles a PDF or table function can operate on.</summary>
    /// <param name="name">The PDF or table tool name.</param>
    /// <param name="local">The original local attachment, if any.</param>
    public string[] Handles(string name, Attachment? local)
    {
        bool pdf = name is ToolNames.PDF_SEARCH or ToolNames.PDF_READ_PAGE;
        bool Matches(Attachment? file) => pdf ? file?.Pdf is not null : file is { Sheets.IsEmpty: false };
        var web = _files.Where(pair => Matches(pair.Value.File)).Select(pair => pair.Key);
        return Matches(local) ? [LOCAL_HANDLE, .. web] : [.. web];
    }

    /// <summary>Gets the number of unique downloaded documents.</summary>
    public int Count => _files.Count;
    /// <summary>Maximum distinct documents retained during one task.</summary>
    public const int MAX_DOCUMENTS = 3;
    /// <summary>The handle reserved for the command-line attachment.</summary>
    public const string LOCAL_HANDLE = "local";
    private readonly Dictionary<string, WebDocument> _files = [];
    private readonly Dictionary<Uri, string> _handles = [];
}
