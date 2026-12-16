using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Models.Runs;

/// <summary>Limits the attachment content submitted across all tool calls in a single task.</summary>
public sealed class AttachmentAllowance
{
    /// <summary>Creates a fresh allowance for one agent run.</summary>
    /// <param name="webDocumentsEnabled">Whether the run can fetch external documents.</param>
    public AttachmentAllowance(bool webDocumentsEnabled = false)
    {
        WebDocumentsEnabled = webDocumentsEnabled;
    }

    /// <summary>Gets whether external document downloads are authorized.</summary>
    public bool WebDocumentsEnabled { get; }
    /// <summary>Gets the catalog shared by all turns in this run.</summary>
    public DocumentCatalog Documents { get; } = new();

    /// <summary>Gets the catalog advertised for the current model turn.</summary>
    public DocumentCatalog AvailableDocuments => _turnDocuments ?? Documents;

    /// <summary>Prepares the tools and remembers the selection contract advertised for this turn.</summary>
    /// <param name="task">The original task and its tool permissions.</param>
    public AgentTask PrepareTurn(AgentTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        RequireTextHandle = false;
        _currentFile = task.Attachment;
        _turnDocuments = Documents.Snapshot(task.Files);
        return task.WithDocuments(_turnDocuments);
    }

    /// <summary>Requires an explicit document on each batched read of multiple attached text files.</summary>
    /// <param name="readCount">Number of read_file calls requested on this turn.</param>
    public void PrepareTextReads(int readCount) =>
        RequireTextHandle = readCount > 1 && _currentFile?.HasText == true && AvailableDocuments.HasAttachedText;

    /// <summary>Gets whether falling back to the active file would make the current reads ambiguous.</summary>
    public bool RequireTextHandle { get; private set; }

    /// <summary>Reserves a local OCR attempt before rendering or recognizing a page.</summary>
    public bool TryReadOcr() => _reads.TryReadOcr();

    /// <summary>Reserves one Wikidata search or relation lookup for this task.</summary>
    public bool TryLookupEntity() => WebDocumentsEnabled && _reads.TryLookupEntity();

    /// <summary>Reserves one HTML fetch before sending the request.</summary>
    public bool TryReadPage() => WebDocumentsEnabled && _reads.TryReadPage();

    /// <summary>Запоминает превышение размера HTML в рамках одного запуска.</summary>
    /// <param name="url">Адрес страницы без фрагмента.</param>
    public void MarkOversizedPage(Uri url) => _oversizedPages.TryAdd(url, 0);

    /// <summary>Проверяет, превышала ли страница лимит загрузки в этом запуске.</summary>
    /// <param name="url">Адрес страницы без фрагмента.</param>
    public bool IsOversizedPage(Uri url) => _oversizedPages.ContainsKey(url);

    /// <summary>Reserves a single transcription attempt per selected audio file.</summary>
    public bool TryStartTranscription()
    {
        lock (_transcribed)
        {
            return _transcribed.Add(_currentFile);
        }
    }

    /// <summary>Checks an observed result against the remaining allowance before returning it to the model.</summary>
    /// <param name="result">The local function result.</param>
    public ToolExecution Admit(ToolExecution result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Image is not null && !_previewed.Add(_currentFile))
        {
            return ToolExecution.Failed(result.Call, "The preview was already supplied. Use the earlier image.");
        }

        if (result.Error is null && result.Call.Name == ToolNames.DOCX_FIND)
        {
            if (result.Output.Length > _remainingWordCharacters)
            {
                return ToolExecution.Failed(result.Call,
                    "DOCX text budget exceeded. Use the excerpts already returned.");
            }

            _remainingWordCharacters -= result.Output.Length;
        }

        int pdfCharacters = result.Error is null && result.Call.Name is ToolNames.PDF_SEARCH or ToolNames.PDF_READ_PAGE
            ? result.Output.Length : result.Search?.PdfCharacters ?? 0;
        if (pdfCharacters > _remainingPdfCharacters)
        {
            return ToolExecution.Failed(result.Call, "PDF text budget exceeded. Use the excerpts already returned.");
        }

        _remainingPdfCharacters -= pdfCharacters;

        return result;
    }

    /// <summary>Maximum HTML reads shared by live and archived pages for one task.</summary>
    public const int MAX_PAGE_READS = 3;
    /// <summary>Maximum PDF result characters supplied across an entire task, including excerpt headers.</summary>
    public const int MAX_PDF_CHARACTERS = 4096;
    private const int MAX_WORD_CHARACTERS = 4096;
    private int _remainingWordCharacters = MAX_WORD_CHARACTERS;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Uri, byte> _oversizedPages = new();
    private readonly ReadBudget _reads = new();
    private DocumentCatalog? _turnDocuments;
    private int _remainingPdfCharacters = MAX_PDF_CHARACTERS;
    private Attachment? _currentFile;
    private readonly HashSet<Attachment?> _previewed = [];
    private readonly HashSet<Attachment?> _transcribed = [];
}
