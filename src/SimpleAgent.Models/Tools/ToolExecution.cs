using System.Collections.Immutable;
using System.Globalization;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Entities;
using SimpleAgent.Models.Measurements;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Time;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Models.Tools;

/// <summary>Correlates a completed local tool invocation with its output or recoverable failure.</summary>
public sealed class ToolExecution
{
    private ToolExecution(FunctionCall call, string output, string? error = null)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(output);
        Call = call;
        Output = output;
        Error = error;
    }

    private ToolExecution(FunctionCall call, DocumentReceipt receipt) : this(call, receipt.Output) =>
        _document = receipt;

    /// <summary>Records the handle and origin of a locally parsed download.</summary>
    /// <param name="call">The originating open_document call.</param>
    /// <param name="handle">The canonical web document identifier, such as web1.</param>
    /// <param name="document">The opened document and final address.</param>
    public static ToolExecution FromDocument(FunctionCall call, string handle, WebDocument document)
        => FromWebDocument(call, DocumentHandle.Parse(handle), document);

    /// <summary>Records the identifier and source of a validated web download.</summary>
    /// <param name="call">The originating open_document call.</param>
    /// <param name="handle">The registered web document identifier.</param>
    /// <param name="document">The opened document.</param>
    public static ToolExecution FromWebDocument(FunctionCall call, DocumentHandle handle, WebDocument document)
    {
        RequireTool(call, ToolNames.OPEN_DOCUMENT);
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(document);
        if (!handle.IsWebDocument)
        {
            throw new ArgumentException("Expected a web document handle.", nameof(handle));
        }

        return new(call, DocumentReceipt.Download(handle, document));
    }

    /// <summary>Records the bounded directory listing returned by the ZIP reader.</summary>
    /// <param name="call">The originating archive list call.</param>
    /// <param name="listing">The visible entry names, sizes and availability.</param>
    public static ToolExecution FromArchiveList(FunctionCall call, string listing) =>
        TextResult(call, ToolNames.ARCHIVE_LIST, listing);

    /// <summary>Records a successfully opened ZIP member and its reader handle.</summary>
    /// <param name="call">The originating archive open call.</param>
    /// <param name="handle">The member identifier available on the following turn.</param>
    /// <param name="file">The attachment decoded from the member.</param>
    public static ToolExecution FromArchiveMember(FunctionCall call, DocumentHandle handle, Attachment file)
        => FromArchiveMember(call, handle, file, false);

    /// <summary>Returns a member receipt with an optional bounded read of the selected file.</summary>
    /// <param name="call">The originating archive open call.</param>
    /// <param name="handle">The member identifier available on the following turn.</param>
    /// <param name="file">The attachment decoded from the member.</param>
    /// <param name="inspect">Whether the caller requested the contents of a small text, CSV or JSON file.</param>
    public static ToolExecution FromArchiveMember(FunctionCall call, DocumentHandle handle, Attachment file,
        bool inspect)
    {
        RequireTool(call, ToolNames.ARCHIVE_OPEN);
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(file);
        if (!handle.IsArchiveMember)
        {
            throw new ArgumentException("Expected a ZIP member handle.", nameof(handle));
        }

        return new(call, DocumentReceipt.Member(handle, file, inspect));
    }

    /// <summary>Gets the actual archive path opened by a successful call.</summary>
    public string? OpenedMember => _document?.OpenedMember;

    /// <summary>Records the page excerpt and its observed source.</summary>
    /// <param name="call">The originating page read.</param>
    /// <param name="page">The section or row returned to the model.</param>
    public static ToolExecution FromPage(FunctionCall call, WebPageExcerpt page)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (call.Name is not (ToolNames.READ_WEB_PAGE or ToolNames.INTERACT_WEB_PAGE))
        {
            throw new ArgumentException("Expected a web page reader call.", nameof(call));
        }

        ArgumentNullException.ThrowIfNull(page);
        return new(call, DocumentReceipt.Page(page));
    }

    /// <summary>Returns a dated passage and citation to the exact replay used for the lookup.</summary>
    /// <param name="call">The historical page call.</param>
    /// <param name="capture">The verified snapshot.</param>
    public static ToolExecution FromArchivedPage(FunctionCall call, ArchivedPage capture)
    {
        RequireTool(call, ToolNames.READ_ARCHIVED_PAGE);
        ArgumentNullException.ThrowIfNull(capture);
        return new(call, DocumentReceipt.Snapshot(capture));
    }

    /// <summary>Gets the verified historical snapshot used for an archived page read.</summary>
    public ArchivedPage? Capture => _document?.Capture;

    /// <summary>Gets the verified source address of a document opened in this run.</summary>
    public SourceCitation? DocumentSource => _document?.Source ?? EntityData?.Source;

    /// <summary>Records the receipt from publishing a Markdown report.</summary>
    /// <param name="call">The originating export call.</param>
    /// <param name="receipt">The writer's confirmation.</param>
    public static ToolExecution FromReport(FunctionCall call, string receipt)
    {
        RequireTool(call, ToolNames.WRITE_REPORT);
        ArgumentException.ThrowIfNullOrWhiteSpace(receipt);
        return new(call, receipt);
    }

    /// <summary>Correlates a bounded transcript with the audio function that requested it.</summary>
    /// <param name="call">The originating transcription call.</param>
    /// <param name="text">The spoken content returned by the transcription service.</param>
    public static ToolExecution FromTranscript(FunctionCall call, string text)
    {
        RequireTool(call, ToolNames.TRANSCRIBE_AUDIO);
        if (string.IsNullOrWhiteSpace(text) || text.Length > MAX_TRANSCRIPT_CHARACTERS)
        {
            throw new InvalidDataException("The transcription service returned empty or oversized text.");
        }

        return new(call, text);
    }

    /// <summary>Records the labeled excerpt from a local OCR call.</summary>
    /// <param name="call">The originating function call.</param>
    /// <param name="excerpt">The recognized lines and source geometry.</param>
    public static ToolExecution FromOcr(FunctionCall call, string excerpt)
    {
        RequireTool(call, ToolNames.OCR_READ);
        ArgumentException.ThrowIfNullOrWhiteSpace(excerpt);
        return new(call, excerpt);
    }

    /// <summary>Records the output of a tool connected for the current run.</summary>
    /// <param name="call">The originating function call.</param>
    /// <param name="output">The tool result to pass back to the model.</param>
    public static ToolExecution FromExternalTool(FunctionCall call, string output) => new(call, output);

    /// <summary>Records the local file requested for the following model turn.</summary>
    /// <param name="call">The attachment selection call.</param>
    /// <param name="number">The one-based file number.</param>
    public static ToolExecution FromFileSelection(FunctionCall call, int number) =>
        new(call, $"File {number} selected for the next turn.") { FileNumber = number };

    /// <summary>Gets the requested attachment number.</summary>
    public int? FileNumber { get; private init; }

    /// <summary>Records the user's clarification for the current model exchange.</summary>
    /// <param name="call">The originating clarification call.</param>
    /// <param name="reply">The user's reply.</param>
    public static ToolExecution FromClarification(FunctionCall call, string reply)
    {
        RequireTool(call, ToolNames.ASK_USER);
        ArgumentException.ThrowIfNullOrWhiteSpace(reply);
        return new(call, reply);
    }

    /// <summary>Records the full text returned by the document reader.</summary>
    /// <param name="call">The originating function call.</param>
    /// <param name="text">The tool's full text result, including empty documents.</param>
    public static ToolExecution FromText(FunctionCall call, string text) =>
        TextResult(call, ToolNames.READ_FILE, text);

    /// <summary>Records structured table output and a short trace of the operation that produced it.</summary>
    /// <param name="call">The table function that ran.</param>
    /// <param name="output">The full result returned to the model.</param>
    /// <param name="summary">The observed sheet, range or row counts.</param>
    public static ToolExecution FromTable(FunctionCall call, string output, string summary)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        if (call.Name is not (ToolNames.TABLE_LIST or ToolNames.TABLE_READ or
            ToolNames.TABLE_QUERY or ToolNames.TABLE_JOIN))
        {
            throw new ArgumentException("Table results must belong to a table tool.", nameof(call));
        }

        return new(call, output) { TableSummary = summary };
    }

    /// <summary>Attaches the observed worksheet values before serialization changes their spelling.</summary>
    /// <param name="cells">Individual cells in the exact range returned by the reader.</param>
    public ToolExecution WithCells(IEnumerable<string> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (Call.Name != ToolNames.TABLE_READ || Error is not null)
        {
            throw new InvalidOperationException("Only successful table reads can carry cells.");
        }
        var copy = (ToolExecution)MemberwiseClone();
        copy.Cells = [.. cells];
        copy.AddressedCells = ImmutableDictionary<string, string>.Empty;
        return copy;
    }

    /// <summary>Retains the exact addresses and values returned by an addressed worksheet read.</summary>
    /// <param name="cells">Cells in reader order, keyed by their worksheet addresses.</param>
    public ToolExecution WithAddressedCells(IReadOnlyDictionary<string, string> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var copy = WithCells(cells.Values);
        copy.AddressedCells = cells.ToImmutableDictionary(StringComparer.Ordinal);
        return copy;
    }

    internal ImmutableDictionary<string, string> AddressedCells { get; private set; }
        = ImmutableDictionary<string, string>.Empty;

    /// <summary>Gets the values read from the selected worksheet range, in row order.</summary>
    public ImmutableArray<string> Cells { get; private set; } = [];

    /// <summary>Records the observed source ranges and the ranked comparison sent to the model.</summary>
    /// <param name="call">The table comparison call.</param>
    /// <param name="output">The bounded wire representation of the result.</param>
    /// <param name="summary">The source identifiers and ranges in baseline order.</param>
    /// <param name="comparison">The observed matches and ranked changes.</param>
    public static ToolExecution FromComparison(FunctionCall call, string output, string summary,
        TableComparison comparison)
    {
        RequireTool(call, ToolNames.TABLE_COMPARE);
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        ArgumentNullException.ThrowIfNull(comparison);
        return new(call, output) { TableSummary = summary, Comparison = comparison };
    }

    /// <summary>Records the array paths and fields discovered in a JSON document.</summary>
    /// <param name="call">The originating array listing call.</param>
    /// <param name="output">The bounded listing returned to the model.</param>
    /// <param name="index">The source of the listed record arrays.</param>
    public static ToolExecution FromJsonList(FunctionCall call, string output, JsonRecordIndex index)
    {
        RequireTool(call, ToolNames.JSON_LIST);
        ArgumentNullException.ThrowIfNull(index);
        return new(call, output) { ListedArrays = index };
    }

    /// <summary>Gets the JSON arrays discovered by a successful listing.</summary>
    public JsonRecordIndex? ListedArrays { get; private init; }

    /// <summary>Records the executed SQL, its sources and the bounded rows sent back to the model.</summary>
    /// <param name="call">The originating data query.</param>
    /// <param name="output">The result serialized for the model.</param>
    /// <param name="query">The locally executed statement and sources.</param>
    /// <param name="result">The observed rows and column names.</param>
    public static ToolExecution FromQuery(FunctionCall call, string output, WorksheetQuery query,
        WorksheetQueryResult result)
    {
        RequireTool(call, ToolNames.DATA_QUERY);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(result);
        return new(call, output) { QueryData = new(query, result) };
    }

    /// <summary>Gets the worksheet SQL statement and its sources.</summary>
    public WorksheetQuery? Query => QueryData?.Query;
    /// <summary>Gets the observed SQL result.</summary>
    public WorksheetQueryResult? QueryResult => QueryData?.Result;

    private QueryEvidence? QueryData { get; init; }

    /// <summary>Gets the ranked changes produced by a successful comparison.</summary>
    public TableComparison? Comparison { get; private init; }

    /// <summary>Gets the table operation shown in the terminal trace.</summary>
    public string? TableSummary { get; private init; }

    /// <summary>Records the section and matching passage returned from a Word document.</summary>
    /// <param name="call">The originating DOCX lookup.</param>
    /// <param name="excerpt">The bounded result.</param>
    public static ToolExecution FromWord(FunctionCall call, string excerpt) =>
        TextResult(call, ToolNames.DOCX_FIND, excerpt);

    /// <summary>Records a labeled text excerpt produced by a PDF function.</summary>
    /// <param name="call">The PDF function that produced the excerpt.</param>
    /// <param name="excerpt">The bounded page or search result.</param>
    public static ToolExecution FromPdf(FunctionCall call, string excerpt)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (call.Name is not (ToolNames.PDF_SEARCH or ToolNames.PDF_READ_PAGE))
        {
            throw new ArgumentException("Expected a PDF function call.", nameof(call));
        }

        return new(call, excerpt);
    }

    /// <summary>Supplies pixels and a display-safe description of a successful image inspection.</summary>
    /// <param name="call">The originating image inspection.</param>
    /// <param name="image">The bounded JPEG sent to the model.</param>
    public static ToolExecution FromImage(FunctionCall call, ImagePreview image)
    {
        RequireTool(call, ToolNames.INSPECT_IMAGE);
        ArgumentNullException.ThrowIfNull(image);
        string summary = $"JPEG preview · {image.Width} × {image.Height} px · {image.Jpeg.Length} bytes";
        return new(call, summary) { Image = image };
    }

    /// <summary>Gets the image content to return to the vision model.</summary>
    public ImagePreview? Image { get; private init; }

    /// <summary>Records the items or relations actually observed during a Wikidata lookup.</summary>
    /// <param name="call">The originating function call.</param>
    /// <param name="lookup">The bounded Wikidata evidence.</param>
    public static ToolExecution FromEntity(FunctionCall call, EntityLookupResult lookup)
    {
        RequireTool(call, ToolNames.ENTITY_LOOKUP);
        ArgumentNullException.ThrowIfNull(lookup);
        return new(call, lookup.Output) { EntityData = new(null, lookup, null) };
    }

    /// <summary>Records the grouped, cited statements returned by a two-hop Wikidata read.</summary>
    /// <param name="call">The originating function call.</param>
    /// <param name="path">The actual traversal, including unread branches.</param>
    public static ToolExecution FromEntityPath(FunctionCall call, EntityPathResult path)
    {
        RequireTool(call, ToolNames.ENTITY_PATH);
        ArgumentNullException.ThrowIfNull(path);
        return new(call, path.Output) { EntityData = new(null, null, path) };
    }

    /// <summary>Combines the name decision with the original operation, or returns clarification alone.</summary>
    /// <param name="call">The originating Wikidata function call.</param>
    /// <param name="resolution">The name decision based on the observed candidates.</param>
    /// <param name="read">The resulting property or path execution when a candidate was selected.</param>
    public static ToolExecution FromResolution(FunctionCall call, EntityResolution resolution, ToolExecution? read)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(resolution);
        if (call.Name is not (ToolNames.ENTITY_LOOKUP or ToolNames.ENTITY_PATH) ||
            (resolution.Selected is null) != (read is null) || (read is not null && read.Call != call))
        {
            throw new ArgumentException("Expected a name decision for the originating Wikidata call.");
        }

        string output = read is null ? resolution.Output : $"{resolution.Output}\n{read.Output}";
        return new(call, output, read?.Error)
        {
            EntityData = new(resolution, read?.Entity, read?.EntityPath)
        };
    }

    /// <summary>Gets the name resolution returned before any Wikidata statements.</summary>
    public EntityResolution? Resolution => EntityData?.Resolution;

    /// <summary>Gets the evidence collected by a two-hop Wikidata read.</summary>
    public EntityPathResult? EntityPath => EntityData?.Path;

    /// <summary>Gets the evidence returned by a successful Wikidata lookup.</summary>
    public EntityLookupResult? Entity => EntityData?.Lookup;

    private EntityEvidence? EntityData { get; init; }

    /// <summary>Records the excerpts returned by the cross-document search.</summary>
    /// <param name="call">The originating evidence_find call.</param>
    /// <param name="result">The matching lines or pages from the available sources.</param>
    public static ToolExecution FromEvidence(FunctionCall call, EvidenceSearchResult result)
    {
        RequireTool(call, ToolNames.EVIDENCE_FIND);
        ArgumentNullException.ThrowIfNull(result);
        return new(call, result.Output) { Search = result };
    }

    /// <summary>Gets the evidence returned by a successful literal search.</summary>
    public EvidenceSearchResult? Search { get; private init; }

    /// <summary>Records the reference units and the quantity produced by a local unit conversion.</summary>
    /// <param name="call">The originating unit_convert call.</param>
    /// <param name="result">The observed conversion.</param>
    public static ToolExecution FromConversion(FunctionCall call, UnitConversion result)
    {
        RequireTool(call, ToolNames.UNIT_CONVERT);
        ArgumentNullException.ThrowIfNull(result);
        string output = string.Join("\n", result.Rules.Append(result.Equation));
        return new(call, output) { Conversion = result };
    }

    /// <summary>Gets the observed unit conversion.</summary>
    public UnitConversion? Conversion { get; private init; }

    /// <summary>Records the local and UTC evidence from the date tool.</summary>
    /// <param name="call">The originating date_math call.</param>
    /// <param name="result">The resolved conversion or elapsed interval.</param>
    public static ToolExecution FromTime(FunctionCall call, TimeCalculation result)
    {
        RequireTool(call, ToolNames.DATE_MATH);
        ArgumentNullException.ThrowIfNull(result);
        string output = string.Join("\n", result.Evidence.Select(row => $"{row.Label}: {row.Value}"));
        return new(call, output) { Time = result };
    }

    /// <summary>Gets the observed date calculation.</summary>
    public TimeCalculation? Time { get; private init; }

    /// <summary>Records a calculator result in both provider and display form.</summary>
    /// <param name="call">The originating function call.</param>
    /// <param name="value">The calculation that actually ran.</param>
    public static ToolExecution FromCalculation(FunctionCall call, Calculation value)
    {
        RequireTool(call, ToolNames.CALCULATOR);
        ArgumentNullException.ThrowIfNull(value);
        return new(call, value.Value.ToString(CultureInfo.InvariantCulture)) { Calculation = value };
    }

    /// <summary>Records a tool failure the model may correct on a subsequent turn.</summary>
    /// <param name="call">The originating function call.</param>
    /// <param name="error">The failure reason.</param>
    public static ToolExecution Failed(FunctionCall call, string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new(call, $"Tool error: {error}", error);
    }

    /// <summary>Records a local checkpoint and returns a recoverable error on mismatch.</summary>
    /// <param name="checkpoint">The check performed against this result.</param>
    public ToolExecution WithCheckpoint(TaskCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        if (Error is not null && checkpoint.Verified)
        {
            throw new InvalidOperationException("A failed read cannot establish checkpoint evidence.");
        }

        var result = checkpoint.Verified ? (ToolExecution)MemberwiseClone()
            : Failed(Call, string.Join(" · ", new[] { Error, checkpoint.Requirement, checkpoint.Source,
                checkpoint.Evidence }.OfType<string>()));
        // A failed check still belongs to the source file, but cannot supply evidence.
        result.DocumentName = DocumentName;
        result.Checkpoint = checkpoint;
        return result;
    }

    /// <summary>Gets the local observation attached to this result.</summary>
    public TaskCheckpoint? Checkpoint { get; private set; }

    private static ToolExecution TextResult(FunctionCall call, string name, string output)
    {
        RequireTool(call, name);
        return new(call, output);
    }

    private static void RequireTool(FunctionCall call, string name)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (call.Name != name)
        {
            throw new ArgumentException($"This result requires a {name} call.", nameof(call));
        }
    }

    /// <summary>Records the document selected by the dispatcher for this operation.</summary>
    /// <param name="origin">Observed file name and optional page or range.</param>
    public ToolExecution WithOrigin(string origin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(origin);
        var copy = (ToolExecution)MemberwiseClone();
        copy.Origin = origin;
        return copy;
    }

    /// <summary>Stores an exact attachment name separately from its human-readable location.</summary>
    /// <param name="name">Name of the document actually read.</param>
    /// <param name="location">Page or table description, empty for an entire file.</param>
    public ToolExecution WithDocument(string name, string location)
    {
        ArgumentNullException.ThrowIfNull(location);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var copy = WithOrigin(location.Length == 0 ? name : $"{name} · {location}");
        copy.DocumentName = name;
        return copy;
    }

    /// <summary>Reads a physical page and binds its version label to the resulting observation.</summary>
    /// <param name="call">The page read requested by the model.</param>
    /// <param name="pdf">Local text snapshot used for both page selection and extraction.</param>
    /// <param name="page">One-based physical page number.</param>
    /// <param name="offset">Character offset on that page.</param>
    public static ToolExecution FromPage(FunctionCall call, PdfTextDocument pdf, int page, int offset)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(pdf);
        var result = FromPdf(call, pdf.ReadPage(page, offset));
        result.CurrentSignedPage = call.Name == ToolNames.PDF_READ_PAGE && pdf.CurrentSignedPage == page;
        return result;
    }

    /// <summary>Gets whether this read targeted the sole page labelled current and signed.</summary>
    public bool CurrentSignedPage { get; private set; }

    /// <summary>Gets the exact input name, independent of punctuation in the page or sheet label.</summary>
    public string? DocumentName { get; private set; }

    /// <summary>Gets the resolved document label before a later attachment switch.</summary>
    public string? Origin { get; private set; }

    /// <summary>Gets the originating call.</summary>
    public FunctionCall Call { get; }
    /// <summary>Gets the full text returned to the model.</summary>
    public string Output { get; }
    /// <summary>Gets the executed equation, when successful.</summary>
    public Calculation? Calculation { get; private init; }
    /// <summary>Gets the reason for a failed attempt.</summary>
    public string? Error { get; }

    private const int MAX_TRANSCRIPT_CHARACTERS = 4096;
    private readonly DocumentReceipt? _document;
}
