using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Measurements;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using SimpleAgent.Tools;

namespace SimpleAgent.OpenAI;

/// <summary>Maps OpenAI function schemas and JSON arguments to local tool executions.</summary>
public sealed class Toolbox : ILocalTools
{
    /// <summary>Creates a toolbox without permission to write reports.</summary>
    public Toolbox() => _tools = new LocalTools();

    /// <summary>Creates a toolbox with a writer bound to the selected destination.</summary>
    /// <param name="reports">The authorized report writer.</param>
    public Toolbox(IReportWriter reports)
    {
        ArgumentNullException.ThrowIfNull(reports);
        _tools = new LocalTools(reports: reports);
    }

    /// <summary>Creates a toolbox with a transcription client and an optional authorized report writer.</summary>
    /// <param name="transcription">The audio transcription transport.</param>
    /// <param name="reports">The report writer when export is enabled.</param>
    /// <param name="documents">The public document reader when web access is enabled.</param>
    /// <param name="pages">The static HTML reader when web access is enabled.</param>
    /// <param name="ocr">The local scan and screenshot reader.</param>
    public Toolbox(TranscriptionClient transcription, IReportWriter? reports, IWebDocumentReader? documents = null,
        IWebPageReader? pages = null, IOcrReader? ocr = null) : this(transcription,
            reports, documents, pages, ocr, null)
    {
    }

    /// <summary>Creates a toolbox with the configured document readers and transports.</summary>
    /// <param name="transcription">The audio transcription transport.</param>
    /// <param name="reports">The report writer when export is enabled.</param>
    /// <param name="documents">The public document reader when web access is enabled.</param>
    /// <param name="pages">The static HTML reader when web access is enabled.</param>
    /// <param name="ocr">The local scan and screenshot reader.</param>
    /// <param name="archives">The local ZIP member decoder.</param>
    public Toolbox(TranscriptionClient transcription, IReportWriter? reports, IWebDocumentReader? documents,
        IWebPageReader? pages, IOcrReader? ocr, IArchiveMemberReader? archives)
        : this(transcription, reports, documents, pages, ocr, archives, null)
    {
    }

    /// <summary>Creates a toolbox with document readers and local worksheet SQL execution.</summary>
    /// <param name="transcription">The audio transport.</param>
    /// <param name="reports">The authorized report writer.</param>
    /// <param name="documents">The public document reader.</param>
    /// <param name="pages">The public page reader.</param>
    /// <param name="ocr">The scan reader.</param>
    /// <param name="archives">The archive decoder.</param>
    /// <param name="queries">The local worksheet query reader.</param>
    public Toolbox(TranscriptionClient transcription, IReportWriter? reports, IWebDocumentReader? documents,
        IWebPageReader? pages, IOcrReader? ocr, IArchiveMemberReader? archives, IWorksheetQueryReader? queries)
        : this(transcription, reports, documents, pages, ocr, archives, queries, null) { }

    /// <summary>Creates a toolbox with all configured local and public data readers.</summary>
    /// <param name="transcription">The audio transport.</param>
    /// <param name="reports">The authorized report writer.</param>
    /// <param name="documents">The public document reader.</param>
    /// <param name="pages">The public page reader.</param>
    /// <param name="ocr">The scan reader.</param>
    /// <param name="archives">The archive decoder.</param>
    /// <param name="queries">The local worksheet query reader.</param>
    /// <param name="entities">The Wikidata reader for web-enabled tasks.</param>
    public Toolbox(TranscriptionClient transcription, IReportWriter? reports, IWebDocumentReader? documents,
        IWebPageReader? pages, IOcrReader? ocr, IArchiveMemberReader? archives, IWorksheetQueryReader? queries,
        IEntityReader? entities)
        : this((ITranscriptionClient)transcription, reports, documents, pages, ocr, archives, queries, entities) { }

    /// <summary>Creates a toolbox with all configured local and public data readers.</summary>
    /// <param name="transcription">The audio transport.</param>
    /// <param name="reports">The authorized report writer.</param>
    /// <param name="documents">The public document reader.</param>
    /// <param name="pages">The public page reader.</param>
    /// <param name="ocr">The scan reader.</param>
    /// <param name="archives">The archive decoder.</param>
    /// <param name="queries">The local worksheet query reader.</param>
    /// <param name="entities">The Wikidata reader for web-enabled tasks.</param>
    public Toolbox(ITranscriptionClient transcription, IReportWriter? reports, IWebDocumentReader? documents = null,
        IWebPageReader? pages = null, IOcrReader? ocr = null, IArchiveMemberReader? archives = null,
        IWorksheetQueryReader? queries = null,
        IEntityReader? entities = null)
    {
        ArgumentNullException.ThrowIfNull(transcription);
        _tools = new LocalTools(transcription, reports, documents, pages, ocr, archives, queries, entities);
    }

    /// <inheritdoc/>
    public IInteractiveWebSession? StartWebSession() => _tools.StartWebSession();

    /// <inheritdoc/>
    public ToolExecution Execute(FunctionCall call, Attachment? attachment) => _tools.Execute(call, attachment);

    /// <inheritdoc/>
    public Task<ToolExecution> ExecuteAsync(FunctionCall call, Attachment? attachment, AttachmentAllowance allowance,
        CancellationToken token) => _tools.ExecuteAsync(call, attachment, allowance, token);

    /// <inheritdoc/>
    public Task<ToolExecution> ExecuteAsync(FunctionCall call, Attachment? attachment, AttachmentAllowance allowance,
        CancellationToken token, IInteractiveWebSession? session) =>
        _tools.ExecuteAsync(call, attachment, allowance, token, session);

    private readonly ILocalTools _tools;
}
