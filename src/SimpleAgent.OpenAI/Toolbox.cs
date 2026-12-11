using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Measurements;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Maps OpenAI function schemas and JSON arguments to local tool executions.</summary>
public sealed class Toolbox : ILocalTools
{
    /// <summary>Creates a toolbox without permission to write reports.</summary>
    public Toolbox() { }

    /// <summary>Creates a toolbox with a writer bound to the selected destination.</summary>
    /// <param name="reports">The authorized report writer.</param>
    public Toolbox(IReportWriter reports)
    {
        ArgumentNullException.ThrowIfNull(reports);
        _reports = reports;
    }

    /// <summary>Creates a toolbox with a transcription client and an optional authorized report writer.</summary>
    /// <param name="transcription">The audio transcription transport.</param>
    /// <param name="reports">The report writer when export is enabled.</param>
    /// <param name="documents">The public document reader when web access is enabled.</param>
    /// <param name="pages">The static HTML reader when web access is enabled.</param>
    /// <param name="ocr">The local scan and screenshot reader.</param>
    public Toolbox(TranscriptionClient transcription, IReportWriter? reports, IWebDocumentReader? documents = null,
        IWebPageReader? pages = null, IOcrReader? ocr = null) : this(transcription, reports, documents, pages, ocr, null)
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
    {
        _entities = entities;
        _queries = queries;
        ArgumentNullException.ThrowIfNull(transcription);
        _transcription = transcription;
        _documents = documents;
        _pages = pages;
        _ocr = ocr;
        _archives = archives;
        _reports = reports;
    }

    internal static IEnumerable<object> Definitions(AgentTask task, bool includeSearch = true) =>
        task.Tools.Where(name => includeSearch || name != ToolNames.WEB).Select<string, object>(name =>
        name switch
        {
            ToolNames.SELECT_ATTACHMENT => Function(name,
                $"Current file: {task.Attachment!.Name}. Select a file for readers that lack a document argument. " +
                "For table tools use the file handles directly; table_list calls can be batched. " +
                string.Join(", ", task.Files.Select((file, index) => $"{index + 1}: {file.Name}")),
                new { number = new { type = "integer" } }, ["number"]),
            ToolNames.ASK_USER => Function(name,
                "Ask the user one focused question when a choice or missing evidence blocks the task. " +
                "Ask for the specific source, URL or data if available tools could not find it. Mention known " +
                "options when useful. Return this as the only pending function call, then use the reply to " +
                "continue the original task. If the user skips it, explain what remains unresolved. Never ask " +
                "for secrets.",
                new { question = new { type = "string" } }, ["question"]),
            ToolNames.TABLE_LIST or ToolNames.TABLE_READ or ToolNames.TABLE_QUERY => TableFunctions.Definition(name,
                task.Documents?.HandlesFor(name, task.Attachment)),
            ToolNames.PDF_SEARCH or ToolNames.PDF_READ_PAGE => PdfFunctions.Definition(name,
                task.Documents is null ? task.Attachment!.Pdf!.PageCount : null,
                task.Documents?.HandlesFor(name, task.Attachment)),
            ToolNames.JSON_LIST => Function(name,
                "List JSON record array paths, record counts and field names. Use the exact path as sheet in " +
                "data_query and range=null for all records. Use table_read for sample values or further headers.",
                new { }, [], task.Documents?.HandlesFor(name, task.Attachment) ?? [DocumentHandle.Local]),
            ToolNames.DATA_QUERY => DataQueryFunction.Definition(
                task.Documents?.HandlesFor(name, task.Attachment) ?? [DocumentHandle.Local], task.Documents),
            ToolNames.TABLE_JOIN => TableJoinFunction.Definition(
                task.Documents?.HandlesFor(name, task.Attachment) ?? [DocumentHandle.Local]),
            ToolNames.TABLE_COMPARE => TableComparisonFunction.Definition(
                task.Documents?.HandlesFor(name, task.Attachment) ?? [DocumentHandle.Local]),
            ToolNames.ARCHIVE_LIST => Function(name,
                "List exact paths and uncompressed sizes in the attached ZIP. Pick the evidence for this question.",
                new { }, []),
            ToolNames.ARCHIVE_OPEN => Function(name,
                "Open one listed ZIP member. Batch independent opens. On the next turn use evidence_find for " +
                "shared text or IDs, read_file or pdf_read_page for a single document, json_list for JSON, " +
                "or table tools for CSV and XLSX.",
                new { path = new { type = "string" } }, ["path"]),
            ToolNames.ENTITY_LOOKUP => EntityLookupFunction.Definition(),
            ToolNames.ENTITY_PATH => EntityLookupFunction.PathDefinition(),
            ToolNames.INTERACT_WEB_PAGE => InteractiveFunctions.Definition(),
            ToolNames.READ_ARCHIVED_PAGE => Function(name,
                "Read historical HTML for an original public HTTPS URL within an inclusive UTC date window. " +
                "Use YYYY-MM-DD for from and to (same date for one day). Find a short literal such as Adults. " +
                "Returns the actual capture date, archived URL and matching passage.",
                new { url = _textField, from = _textField, to = _textField, find = _textField },
                ["url", "from", "to", "find"]),
            ToolNames.READ_WEB_PAGE => Function(name,
                "Read one excerpt from a public HTTPS HTML page. Use a short literal phrase: for a table, the row " +
                "label; for a download, the visible link label. Returns its section, row or passage and matching URLs.",
                new { url = new { type = "string" }, find = new { type = "string" } }, ["url", "find"]),
            ToolNames.OPEN_DOCUMENT => Function(name,
                "Open a direct public HTTPS PDF, CSV or XLSX link. Returns a document handle. " +
                "Use the PDF or table functions on the next turn to inspect its contents.",
                new { url = new { type = "string" } }, ["url"]),
            ToolNames.DOCX_FIND => Function(name,
                "Find a literal phrase in the attached Word document. Search for a heading, phrase or unique row " +
                "label. Start with occurrence 1. Returns one paragraph or row, its section and match count.",
                new { query = new { type = "string" }, occurrence = new { type = "integer" } }, ["query", "occurrence"]),
            ToolNames.OCR_READ => OcrFunctions.Definition(task.Attachment!.Ocr!),
            ToolNames.TRANSCRIBE_AUDIO => Function(name,
                "Transcribe the attached voice note once with OpenAI. Use the transcript for spoken facts.",
                new Dictionary<string, object>(), []),
            ToolNames.INSPECT_IMAGE => Function(name,
                "Inspect colors, shapes, charts, photos or spatial layout. Returns a low-detail preview once. " +
                "Use ocr_read for a timetable, departure board, printed label or other text lookup.",
                new Dictionary<string, object>(), []),
            ToolNames.WRITE_REPORT => Function(name,
                "Save the final Markdown report after gathering evidence. Include the calculation, date and source " +
                "when relevant. Call this before answering. The user has already selected the destination.",
                new { markdown = new { type = "string" } }, ["markdown"]),
            ToolNames.WEB => new { type = ToolNames.WEB },
            ToolNames.EVIDENCE_FIND => Function(name,
                "Search all currently opened TXT, Markdown and text PDF documents for one literal phrase or ID. " +
                "Returns up to five short quotes with file handles and line or physical page numbers. " +
                "For a ZIP open the relevant members first. Use the identifier shared by the documents.",
                new { query = _textField }, ["query"]),
            ToolNames.UNIT_CONVERT => Function(name,
                "Convert a measurement between compatible units before comparing quantities. Temperatures are " +
                "absolute, oz is mass, US gal is liquid, and d is a fixed 24 hours. Supply canonical symbols.",
                new { value = new { type = "number" }, from = _unitSymbol, to = _unitSymbol }, ["value", "from", "to"]),
            ToolNames.DATE_MATH => DateMathFunction.Definition(),
            ToolNames.CALCULATOR => Function(name, "Perform one exact decimal arithmetic operation.", new
            {
                operation = new { type = "string", @enum = _operations.Keys },
                left = new { type = "number" },
                right = new { type = "number" }
            }, ["operation", "left", "right"]),
            ToolNames.READ_FILE when task.Attachment?.Archive is not null => Function(name,
                "Read the complete UTF-8 text of a ZIP member. For JSON record analysis, start with json_list.",
                new { }, [],
                task.Documents!.HandlesFor(name, task.Attachment)),
            ToolNames.READ_FILE when task.Attachment?.Json is not null => Function(name,
                "Return the entire raw JSON for metadata outside record arrays or a literal text check. " +
                "For a question about records, call json_list first and pass its array path to data_query.",
                new { }, []),
            ToolNames.READ_FILE => Function(name, "Read the supplied document as data. File name: " +
                task.Attachment!.Name, new Dictionary<string, object>(), []),
            _ when task.ExternalTools.TryGetValue(name, out var tool) => new
            {
                type = "function",
                name,
                description = tool.Description,
                parameters = JsonSerializer.Deserialize<JsonElement>(tool.InputSchema),
                strict = false
            },
            _ => throw new InvalidOperationException($"Unknown tool definition: {name}.")
        });

    /// <inheritdoc/>
    public ToolExecution Execute(FunctionCall call, Attachment? attachment) => Execute(call, attachment, null);

    private ToolExecution Execute(FunctionCall call, Attachment? attachment, DocumentCatalog? catalog,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(call);
        try
        {
            using JsonDocument document = JsonDocument.Parse(call.Arguments);
            JsonElement args = document.RootElement;
            if (args.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("Expected a JSON object.");
            }

            bool archivedText = call.Name == ToolNames.READ_FILE && attachment?.Archive is not null;
            if (archivedText || call.Name is ToolNames.PDF_SEARCH or ToolNames.PDF_READ_PAGE or ToolNames.TABLE_LIST
                or ToolNames.TABLE_READ or ToolNames.TABLE_QUERY or ToolNames.JSON_LIST)
            {
                attachment = SelectDocument(args, attachment, catalog);
            }

            var result = call.Name switch
            {
                ToolNames.JSON_LIST when attachment?.Json is { } json => TableFunctions.ListArrays(call, json),
                ToolNames.DATA_QUERY when _queries is not null =>
                    DataQueryFunction.Execute(call, args, attachment, catalog, _queries, token),
                ToolNames.TABLE_JOIN => TableJoinFunction.Execute(call, args, attachment, catalog),
                ToolNames.TABLE_COMPARE => TableComparisonFunction.Execute(call, args, attachment, catalog),
                ToolNames.PDF_SEARCH or ToolNames.PDF_READ_PAGE when attachment?.Pdf is { } pdf =>
                    PdfFunctions.Execute(call, args, pdf),
                ToolNames.DOCX_FIND when attachment?.Word is { } word => ToolExecution.FromWord(call,
                    word.Find(args.Required("query"), args.GetProperty("occurrence").GetInt32())),
                ToolNames.INSPECT_IMAGE when attachment?.Image is { } preview => ToolExecution.FromImage(call, preview),
                ToolNames.WRITE_REPORT when _reports is not null => ToolExecution.FromReport(call,
                    _reports.Write(args.Required("markdown"))),
                ToolNames.EVIDENCE_FIND => ToolExecution.FromEvidence(call,
                    (catalog ?? new DocumentCatalog()).FindEvidence(args.Required("query"), attachment, token)),
                ToolNames.UNIT_CONVERT => ToolExecution.FromConversion(call, UnitConversion.Convert(
                    args.GetProperty("value").GetDecimal(), args.Required("from"), args.Required("to"))),
                ToolNames.DATE_MATH => DateMathFunction.Execute(call, args),
                ToolNames.CALCULATOR => ToolExecution.FromCalculation(call, Calculate(args)),
                ToolNames.READ_FILE when attachment is { HasText: true } &&
                    (!archivedText || attachment.Sheets.IsEmpty || attachment.Json is not null) =>
                    ToolExecution.FromText(call, attachment.Content),
                ToolNames.TABLE_LIST or ToolNames.TABLE_READ or ToolNames.TABLE_QUERY
                    when attachment is { Sheets.IsEmpty: false } => TableFunctions.Execute(call, args, attachment),
                _ => throw new FormatException("This tool is unavailable.")
            };
            if (SupportsTextCheck(call.Name) && attachment is not null)
            {
                string source = args.TryGetProperty("document", out var handle)
                    ? $"{handle.GetString()}/{attachment.Name}" : attachment.Name;
                return CheckText(result, args, source);
            }

            return result;
        }
        catch (Exception ex) when (ex is ArithmeticException or FormatException or JsonException
            or KeyNotFoundException or InvalidOperationException or InvalidDataException)
        {
            return ToolExecution.Failed(call, ex.Message);
        }
    }

    private static bool SupportsTextCheck(string name) =>
        name is ToolNames.READ_FILE or ToolNames.PDF_READ_PAGE or ToolNames.READ_WEB_PAGE;

    private static ToolExecution CheckText(ToolExecution result, JsonElement args, string source)
    {
        if (!args.TryGetProperty(EXPECTED_TEXT, out var field) || field.ValueKind == JsonValueKind.Null)
        {
            return result;
        }

        string marker = args.Required(EXPECTED_TEXT);
        if (string.IsNullOrWhiteSpace(marker))
        {
            throw new FormatException("Supply nonblank expected_text or null.");
        }

        string text = result.Output;
        if (result.Call.Name == ToolNames.PDF_READ_PAGE)
        {
            int header = text.IndexOf('\n');
            source += $" · {text[..header]}";
            text = text[(header + 1)..];
        }

        if (result.Call.Name == ToolNames.READ_WEB_PAGE)
        {
            int links = text.IndexOf("\nLink: ", StringComparison.Ordinal);
            if (links >= 0)
            {
                text = text[..links];
            }
        }

        return result.WithCheckpoint(TaskCheckpoint.ForText(marker, source, text));
    }

    private static Attachment? SelectDocument(JsonElement args, Attachment? local, DocumentCatalog? catalog)
    {
        if (!args.TryGetProperty("document", out var selected))
        {
            return catalog is { Count: > 0 } or { MemberCount: > 0 }
                ? throw new FormatException("Choose a document handle from the available tools.")
                : local;
        }

        string name = selected.GetString() ?? throw new FormatException("Expected a document handle.");
        var handle = DocumentHandle.Parse(name);
        return handle == DocumentHandle.Local ? local :
            catalog?.ResolveFile(handle) ?? throw new FormatException("Unknown web document handle.");
    }

    /// <inheritdoc/>
    public IInteractiveWebSession? StartWebSession() => _pages?.StartSession();

    /// <inheritdoc/>
    public Task<ToolExecution> ExecuteAsync(FunctionCall call, Attachment? attachment, AttachmentAllowance allowance,
        CancellationToken token) => ExecuteAsync(call, attachment, allowance, token, null);

    /// <inheritdoc/>
    public async Task<ToolExecution> ExecuteAsync(FunctionCall call, Attachment? attachment, AttachmentAllowance allowance,
        CancellationToken token, IInteractiveWebSession? session)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(allowance);
        token.ThrowIfCancellationRequested();
        if (call.Name is ToolNames.ARCHIVE_LIST or ToolNames.ARCHIVE_OPEN)
        {
            return await ArchiveFunctions.ExecuteAsync(call, attachment?.Archive, _archives, allowance.Documents, token);
        }

        if (call.Name == ToolNames.SELECT_ATTACHMENT)
        {
            try
            {
                using var args = JsonDocument.Parse(call.Arguments);
                var root = args.RootElement;
                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("number", out var number)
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
            return await ReadWebAsync(call, allowance, token);
        }

        if (call.Name == ToolNames.OCR_READ)
        {
            return OcrFunctions.Execute(call, attachment?.Ocr, _ocr, allowance, token);
        }

        if (call.Name != ToolNames.TRANSCRIBE_AUDIO)
        {
            return Execute(call, attachment, allowance.AvailableDocuments, token);
        }

        if (attachment?.Audio is not { } audio || _transcription is null)
        {
            return ToolExecution.Failed(call, "Audio transcription requires a voice note.");
        }

        try
        {
            using var args = JsonDocument.Parse(call.Arguments);
            if (args.RootElement.ValueKind != JsonValueKind.Object || args.RootElement.EnumerateObject().Any())
            {
                return ToolExecution.Failed(call, "Audio transcription takes an empty arguments object.");
            }
        }
        catch (JsonException)
        {
            return ToolExecution.Failed(call, "Invalid JSON transcription arguments.");
        }

        if (!allowance.TryStartTranscription())
        {
            return ToolExecution.Failed(call, "The single transcription attempt for this task has already been used.");
        }

        return await _transcription.TranscribeAsync(call, audio, token);
    }

    private async Task<ToolExecution> ReadWebAsync(FunctionCall call, AttachmentAllowance allowance,
        CancellationToken token)
    {
        if (!allowance.WebDocumentsEnabled)
        {
            return ToolExecution.Failed(call, "Web document access is disabled.");
        }

        try
        {
            using var args = JsonDocument.Parse(call.Arguments);
            if (!Uri.TryCreate(args.RootElement.Required("url"), UriKind.Absolute, out var address) ||
                address.Scheme != Uri.UriSchemeHttps)
            {
                throw new FormatException("Expected an absolute public HTTPS document URL.");
            }

            var url = new UriBuilder(address) { Fragment = string.Empty }.Uri;
            if (call.Name is ToolNames.READ_WEB_PAGE or ToolNames.READ_ARCHIVED_PAGE)
            {
                string find = args.RootElement.Required("find");
                if (_pages is null || !allowance.TryReadPage())
                {
                    return ToolExecution.Failed(call, "The page reader is unavailable or its three reads have been used.");
                }

                if (call.Name == ToolNames.READ_ARCHIVED_PAGE)
                {
                    var period = ArchivePeriod.Parse(args.RootElement.Required("from"), args.RootElement.Required("to"));
                    var archived = await _pages.ReadArchivedPageAsync(url, period, find, token);
                    return ToolExecution.FromArchivedPage(call, archived);
                }

                var page = await _pages.ReadPageAsync(url, find, token);
                return CheckText(ToolExecution.FromPage(call, page), args.RootElement, page.Source.Url);
            }

            if (_documents is null)
            {
                return ToolExecution.Failed(call, "Web document access is disabled.");
            }

            var catalog = allowance.Documents;
            var handle = catalog.FindHandle(url);
            if (handle is null)
            {
                if (catalog.Count >= DocumentCatalog.MAX_DOCUMENTS)
                {
                    throw new InvalidDataException("The task's web document limit has been reached.");
                }

                handle = catalog.Register(url, await _documents.ReadAsync(url, token));
            }

            return ToolExecution.FromWebDocument(call, handle, catalog.Resolve(handle));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or TimeoutException
            or FormatException or JsonException or ArgumentException or InvalidOperationException or NotSupportedException
            or KeyNotFoundException)
        {
            return ToolExecution.Failed(call, ex.Message);
        }
    }

    private static Calculation Calculate(JsonElement args)
    {
        decimal left = args.GetProperty("left").GetDecimal();
        decimal right = args.GetProperty("right").GetDecimal();
        string? operation = args.GetProperty("operation").GetString();
        if (operation is null || !_operations.TryGetValue(operation, out var value))
        {
            throw new FormatException("Use add, subtract, multiply or divide.");
        }

        return Calculation.Evaluate(value, left, right);
    }

    internal static object Function(string name, string description, object properties, string[] required,
        DocumentHandle[]? handles = null)
    {
        bool textCheck = SupportsTextCheck(name);
        if (handles is not null || textCheck)
        {
            var fields = JsonSerializer.SerializeToElement(properties).EnumerateObject()
                .ToDictionary(property => property.Name, property => (object)property.Value);
            if (handles is not null)
            {
                fields["document"] = new { type = "string", @enum = handles.Select(handle => handle.Value) };
                required = [.. required, "document"];
            }

            if (textCheck)
            {
                fields[EXPECTED_TEXT] = new { type = new[] { "string", "null" } };
                required = [.. required, EXPECTED_TEXT];
                description += " Use expected_text for a required literal such as a year, or null.";
            }

            properties = fields;
        }

        return new
        {
            type = "function",
            name,
            description,
            strict = true,
            parameters = new { type = "object", properties, required, additionalProperties = false }
        };
    }

    private static readonly object _unitSymbol = new { type = "string", @enum = UnitConversion.Symbols.ToArray() };
    private static readonly object _textField = new { type = "string" };
    private const string EXPECTED_TEXT = "expected_text";
    private readonly IEntityReader? _entities;
    private readonly IOcrReader? _ocr;
    private readonly IWorksheetQueryReader? _queries;
    private readonly IArchiveMemberReader? _archives;
    private readonly IWebPageReader? _pages;
    private readonly IWebDocumentReader? _documents;
    private readonly TranscriptionClient? _transcription;
    private readonly IReportWriter? _reports;
    private static readonly Dictionary<string, ArithmeticOperation> _operations =
        Enum.GetValues<ArithmeticOperation>().ToDictionary(operation => operation.ToString().ToLowerInvariant());
}
