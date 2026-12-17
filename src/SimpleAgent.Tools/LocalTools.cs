using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Measurements;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Dispatches local operations independently of the model provider and its schemas.</summary>
public sealed class LocalTools : ILocalTools
{
    /// <summary>Creates a toolbox with all configured local and public data readers.</summary>
    /// <param name="transcription">The audio transport.</param>
    /// <param name="reports">The authorized report writer.</param>
    /// <param name="documents">The public document reader.</param>
    /// <param name="pages">The public page reader.</param>
    /// <param name="ocr">The scan reader.</param>
    /// <param name="archives">The archive decoder.</param>
    /// <param name="queries">The local worksheet query reader.</param>
    /// <param name="entities">The Wikidata reader for web-enabled tasks.</param>
    public LocalTools(ITranscriptionClient? transcription = null, IReportWriter? reports = null,
        IWebDocumentReader? documents = null,
        IWebPageReader? pages = null, IOcrReader? ocr = null, IArchiveMemberReader? archives = null,
        IWorksheetQueryReader? queries = null,
        IEntityReader? entities = null)
        : this(LocalDispatcherFactory.Create(queries, reports), transcription, documents, pages, ocr,
            archives, entities)
    {
    }

    /// <summary>Connects the registered local dispatcher and the host's asynchronous adapters.</summary>
    /// <param name="local">The synchronous function dispatcher.</param>
    /// <param name="transcription">Audio transport.</param>
    /// <param name="documents">Web document reader.</param>
    /// <param name="pages">Web page reader.</param>
    /// <param name="ocr">Scan reader.</param>
    /// <param name="archives">Archive reader.</param>
    /// <param name="entities">Entity reader.</param>
    public LocalTools(ILocalFunctionDispatcher local, ITranscriptionClient? transcription,
        IWebDocumentReader? documents, IWebPageReader? pages, IOcrReader? ocr, IArchiveMemberReader? archives,
        IEntityReader? entities)
    {
        ArgumentNullException.ThrowIfNull(local);
        _entities = entities;
        _local = local;
        _transcription = transcription;
        _documents = documents;
        _pages = pages;
        _ocr = ocr;
        _archives = archives;
    }

    /// <inheritdoc/>
    public ToolExecution Execute(FunctionCall call, Attachment? attachment) =>
        _local.Execute(call, attachment, null);

    /// <inheritdoc/>
    public IInteractiveWebSession? StartWebSession() => _pages?.StartSession();

    /// <inheritdoc/>
    public Task<ToolExecution> ExecuteAsync(FunctionCall call, Attachment? attachment, AttachmentAllowance allowance,
        CancellationToken token) => ExecuteAsync(call, attachment, allowance, token, null);

    /// <inheritdoc/>
    public async Task<ToolExecution> ExecuteAsync(FunctionCall call, Attachment? attachment,
        AttachmentAllowance allowance,
        CancellationToken token, IInteractiveWebSession? session)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(allowance);
        token.ThrowIfCancellationRequested();
        if (call.Name is ToolNames.ARCHIVE_LIST or ToolNames.ARCHIVE_OPEN)
        {
            return await ArchiveFunctions.ExecuteAsync(call, attachment?.Archive,
                _archives, allowance.Documents, token);
        }

        if (call.Name == ToolNames.SELECT_ATTACHMENT)
        {
            try
            {
                using var args = ToolArguments.Parse(call.Arguments);
                var root = args.RootElement;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(NUMBER_KEY, out var number)
                    && number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out int index))
                {
                    return ToolExecution.FromFileSelection(call, index);
                }
            }
            catch (JsonException)
            {
                return ToolExecution.Failed(call, "Invalid JSON attachment selection.");
            }

            return ToolExecution.Failed(call, "Expected a file number.");
        }

        if (call.Name == ToolNames.INTERACT_WEB_PAGE)
        {
            return await InteractiveFunctions.ExecuteAsync(call, allowance.WebDocumentsEnabled ? session : null, token);
        }

        if (call.Name is ToolNames.ENTITY_LOOKUP or ToolNames.ENTITY_PATH)
        {
            return await EntityLookupFunction.ExecuteAsync(call, _entities, allowance, token);
        }

        if (call.Name is ToolNames.OPEN_DOCUMENT or ToolNames.READ_WEB_PAGE or ToolNames.READ_ARCHIVED_PAGE)
        {
            return await WebReadFunction.ExecuteAsync(call, allowance, _pages, _documents, token);
        }

        if (call.Name == ToolNames.OCR_READ)
        {
            return OcrFunctions.Execute(call, attachment?.Ocr, _ocr, allowance, token);
        }

        if (call.Name != ToolNames.TRANSCRIBE_AUDIO)
        {
            return _local.Execute(call, attachment, allowance.AvailableDocuments, token, allowance.RequireTextHandle);
        }

        return await TranscriptionFunction.ExecuteAsync(call, attachment, allowance, _transcription, token);
    }

    private readonly ILocalFunctionDispatcher _local;
    private readonly IEntityReader? _entities;
    private readonly IOcrReader? _ocr;
    private readonly IArchiveMemberReader? _archives;
    private readonly IWebPageReader? _pages;
    private readonly IWebDocumentReader? _documents;
    private readonly ITranscriptionClient? _transcription;

    private const string NUMBER_KEY = "number";
}
