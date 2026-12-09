using System.Text.Json;
using SimpleAgent.Abstractions;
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
        IWebPageReader? pages = null, IOcrReader? ocr = null)
    {
        ArgumentNullException.ThrowIfNull(transcription);
        _transcription = transcription;
        _documents = documents;
        _pages = pages;
        _ocr = ocr;
        _reports = reports;
    }

    internal static IEnumerable<object> Definitions(AgentTask task, bool includeSearch = true) =>
        task.Tools.Where(name => includeSearch || name != ToolNames.WEB).Select<string, object>(name =>
        name switch
        {
            ToolNames.TABLE_LIST or ToolNames.TABLE_READ or ToolNames.TABLE_QUERY => TableFunctions.Definition(name,
                task.Documents?.Handles(name, task.Attachment)),
            ToolNames.PDF_SEARCH or ToolNames.PDF_READ_PAGE => PdfFunctions.Definition(name,
                task.Documents is null ? task.Attachment!.Pdf!.PageCount : null,
                task.Documents?.Handles(name, task.Attachment)),
            ToolNames.INTERACT_WEB_PAGE => InteractiveFunctions.Definition(),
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
            ToolNames.CALCULATOR => Function(name, "Perform one exact decimal arithmetic operation.", new
            {
                operation = new { type = "string", @enum = Operations.Keys },
                left = new { type = "number" },
                right = new { type = "number" }
            }, ["operation", "left", "right"]),
            ToolNames.READ_FILE => Function(name, "Read the supplied document as data. File name: " +
                task.Attachment!.Name, new Dictionary<string, object>(), []),
            _ => throw new InvalidOperationException($"Unknown tool definition: {name}.")
        });

    /// <inheritdoc/>
    public ToolExecution Execute(FunctionCall call, Attachment? attachment) => Execute(call, attachment, null);

    private ToolExecution Execute(FunctionCall call, Attachment? attachment, DocumentCatalog? catalog)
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

            if (call.Name is ToolNames.PDF_SEARCH or ToolNames.PDF_READ_PAGE or ToolNames.TABLE_LIST
                or ToolNames.TABLE_READ or ToolNames.TABLE_QUERY && args.TryGetProperty("document", out var selected))
            {
                string handle = selected.GetString() ?? throw new FormatException("Expected a document handle.");
                if (handle != DocumentCatalog.LOCAL_HANDLE)
                {
                    attachment = catalog?.Get(handle).File ?? throw new FormatException("Unknown web document handle.");
                }
            }

            return call.Name switch
            {
                ToolNames.PDF_SEARCH or ToolNames.PDF_READ_PAGE when attachment?.Pdf is { } pdf =>
                    PdfFunctions.Execute(call, args, pdf),
                ToolNames.DOCX_FIND when attachment?.Word is { } word => ToolExecution.FromWord(call,
                    word.Find(args.Required("query"), args.GetProperty("occurrence").GetInt32())),
                ToolNames.INSPECT_IMAGE when attachment?.Image is { } preview => ToolExecution.FromImage(call, preview),
                ToolNames.WRITE_REPORT when _reports is not null => ToolExecution.FromReport(call,
                    _reports.Write(args.Required("markdown"))),
                ToolNames.CALCULATOR => ToolExecution.FromCalculation(call, Calculate(args)),
                ToolNames.READ_FILE when attachment is { HasText: true } =>
                    ToolExecution.FromText(call, attachment.Content),
                ToolNames.TABLE_LIST or ToolNames.TABLE_READ or ToolNames.TABLE_QUERY
                    when attachment is { Sheets.IsEmpty: false } => TableFunctions.Execute(call, args, attachment),
                _ => throw new FormatException("This tool is unavailable.")
            };
        }
        catch (Exception ex) when (ex is ArithmeticException or FormatException or JsonException
            or KeyNotFoundException or InvalidOperationException or InvalidDataException)
        {
            return ToolExecution.Failed(call, ex.Message);
        }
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
        if (call.Name == ToolNames.INTERACT_WEB_PAGE)
        {
            return await InteractiveFunctions.ExecuteAsync(call, allowance.WebDocumentsEnabled ? session : null, token);
        }

        if (call.Name is ToolNames.OPEN_DOCUMENT or ToolNames.READ_WEB_PAGE)
        {
            return await ReadWebAsync(call, allowance, token);
        }

        if (call.Name == ToolNames.OCR_READ)
        {
            return OcrFunctions.Execute(call, attachment?.Ocr, _ocr, allowance, token);
        }

        if (call.Name != ToolNames.TRANSCRIBE_AUDIO)
        {
            return Execute(call, attachment, allowance.Documents);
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
            if (call.Name == ToolNames.READ_WEB_PAGE)
            {
                string find = args.RootElement.Required("find");
                if (_pages is null || !allowance.TryReadPage())
                {
                    return ToolExecution.Failed(call, "The page reader is unavailable or its three reads have been used.");
                }

                return ToolExecution.FromPage(call, await _pages.ReadPageAsync(url, find, token));
            }

            if (_documents is null)
            {
                return ToolExecution.Failed(call, "Web document access is disabled.");
            }

            var catalog = allowance.Documents;
            string? handle = catalog.Find(url);
            if (handle is null)
            {
                if (catalog.Count >= DocumentCatalog.MAX_DOCUMENTS)
                {
                    throw new InvalidDataException("The task's web document limit has been reached.");
                }

                handle = catalog.Add(url, await _documents.ReadAsync(url, token));
            }

            return ToolExecution.FromDocument(call, handle, catalog.Get(handle));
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
        if (operation is null || !Operations.TryGetValue(operation, out var value))
        {
            throw new FormatException("Use add, subtract, multiply or divide.");
        }

        return Calculation.Evaluate(value, left, right);
    }

    internal static object Function(string name, string description, object properties, string[] required,
        string[]? handles = null)
    {
        if (handles is not null)
        {
            var fields = JsonSerializer.SerializeToElement(properties).EnumerateObject()
                .ToDictionary(property => property.Name, property => (object)property.Value);
            fields["document"] = new { type = "string", @enum = handles };
            properties = fields;
            required = [.. required, "document"];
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

    private readonly IOcrReader? _ocr;
    private readonly IWebPageReader? _pages;
    private readonly IWebDocumentReader? _documents;
    private readonly TranscriptionClient? _transcription;
    private readonly IReportWriter? _reports;
    private static readonly Dictionary<string, ArithmeticOperation> Operations =
        Enum.GetValues<ArithmeticOperation>().ToDictionary(operation => operation.ToString().ToLowerInvariant());
}
