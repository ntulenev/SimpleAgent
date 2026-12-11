using System.Globalization;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Entities;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Time;
using SimpleAgent.Models.Measurements;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Models.Tools;

/// <summary>Correlates a completed local tool invocation with its output or recoverable failure.</summary>
public sealed class ToolExecution
{
    private ToolExecution(FunctionCall call, string output, Calculation? calculation, string? error)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(output);
        Call = call;
        Output = output;
        Calculation = calculation;
        Error = error;
    }

    /// <summary>Records the handle and origin of a locally parsed download.</summary>
    /// <param name="call">The originating open_document call.</param>
    /// <param name="handle">The task-local handle for subsequent reads.</param>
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
        if (handle == DocumentHandle.Local || handle.IsArchiveMember)
        {
            throw new ArgumentException("Expected a web document handle.", nameof(handle));
        }

        var file = document.File;
        string details = file.Pdf is { } pdf ? $"{pdf.PageCount} PDF page(s)" : $"{file.Sheets.Length} sheet(s)";
        string receipt = $"{handle.Value} · {file.Name} · {details} · {document.Source.AbsoluteUri}";
        return new ToolExecution(call, receipt, null, null)
        {
            DocumentSource = new SourceCitation(file.Name, document.Source.AbsoluteUri)
        };
    }

    /// <summary>Records the bounded directory listing returned by the ZIP reader.</summary>
    /// <param name="call">The originating archive list call.</param>
    /// <param name="listing">The visible entry names, sizes and availability.</param>
    public static ToolExecution FromArchiveList(FunctionCall call, string listing)
    {
        RequireTool(call, ToolNames.ARCHIVE_LIST);
        return new ToolExecution(call, listing, null, null);
    }

    /// <summary>Records a successfully opened ZIP member and its reader handle.</summary>
    /// <param name="call">The originating archive open call.</param>
    /// <param name="handle">The member identifier available on the following turn.</param>
    /// <param name="file">The attachment decoded from the member.</param>
    public static ToolExecution FromArchiveMember(FunctionCall call, DocumentHandle handle, Attachment file)
    {
        RequireTool(call, ToolNames.ARCHIVE_OPEN);
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(file);
        if (!handle.IsArchiveMember)
        {
            throw new ArgumentException("Expected a ZIP member handle.", nameof(handle));
        }

        string reader = file.Json is { } json ? $"JSON · {json.Arrays.Length} record array(s) · use json_list" :
            !file.Sheets.IsEmpty ? $"sheets: {string.Join(", ", file.Sheets.Select(sheet => sheet.Name))}"
            : file.Pdf is { } pdf ? $"{pdf.PageCount} PDF page(s)" : "text for read_file";
        if (file.CanFindEvidence)
        {
            reader += " · evidence_find searches this and other opened text sources in one call";
        }

        return new ToolExecution(call, $"{handle.Value} · {file.Name} · {reader}", null, null)
        {
            OpenedMember = file.Name
        };
    }

    /// <summary>Gets the actual archive path opened by a successful call.</summary>
    public string? OpenedMember { get; private init; }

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
        return new ToolExecution(call, page.Text, null, null) { DocumentSource = page.Source };
    }

    /// <summary>Returns a dated passage and citation to the exact replay used for the lookup.</summary>
    /// <param name="call">The historical page call.</param>
    /// <param name="capture">The verified snapshot.</param>
    public static ToolExecution FromArchivedPage(FunctionCall call, ArchivedPage capture)
    {
        RequireTool(call, ToolNames.READ_ARCHIVED_PAGE);
        ArgumentNullException.ThrowIfNull(capture);
        string timestamp = capture.Captured.ToString("u", CultureInfo.InvariantCulture);
        string output = $"Captured {timestamp}\nOriginal: {capture.Original}\nSnapshot: {capture.Page.Source.Url}" +
            $"\n{capture.Page.Text}";
        return new ToolExecution(call, output, null, null) { Capture = capture, DocumentSource = capture.Page.Source };
    }

    /// <summary>Gets the verified historical snapshot used for an archived page read.</summary>
    public ArchivedPage? Capture { get; private init; }

    /// <summary>Gets the verified source address of a document opened in this run.</summary>
    public SourceCitation? DocumentSource { get; private init; }

    /// <summary>Records the receipt from publishing a Markdown report.</summary>
    /// <param name="call">The originating export call.</param>
    /// <param name="receipt">The writer's confirmation.</param>
    public static ToolExecution FromReport(FunctionCall call, string receipt)
    {
        RequireTool(call, ToolNames.WRITE_REPORT);
        ArgumentException.ThrowIfNullOrWhiteSpace(receipt);
        return new(call, receipt, null, null);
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

        return new(call, text, null, null);
    }

    /// <summary>Records the labeled excerpt from a local OCR call.</summary>
    /// <param name="call">The originating function call.</param>
    /// <param name="excerpt">The recognized lines and source geometry.</param>
    public static ToolExecution FromOcr(FunctionCall call, string excerpt)
    {
        RequireTool(call, ToolNames.OCR_READ);
        ArgumentException.ThrowIfNullOrWhiteSpace(excerpt);
        return new(call, excerpt, null, null);
    }

    /// <summary>Records the output of a tool connected for the current run.</summary>
    /// <param name="call">The originating function call.</param>
    /// <param name="output">The tool result to pass back to the model.</param>
    public static ToolExecution FromExternalTool(FunctionCall call, string output) => new(call, output, null, null);

    /// <summary>Records the local file requested for the following model turn.</summary>
    /// <param name="call">The attachment selection call.</param>
    /// <param name="number">The one-based file number.</param>
    public static ToolExecution FromFileSelection(FunctionCall call, int number) =>
        new(call, $"File {number} selected for the next turn.", null, null) { FileNumber = number };

    /// <summary>Gets the requested attachment number.</summary>
    public int? FileNumber { get; private init; }

    /// <summary>Records the user's clarification for the current model exchange.</summary>
    /// <param name="call">The originating clarification call.</param>
    /// <param name="reply">The user's reply.</param>
    public static ToolExecution FromClarification(FunctionCall call, string reply)
    {
        RequireTool(call, ToolNames.ASK_USER);
        ArgumentException.ThrowIfNullOrWhiteSpace(reply);
        return new(call, reply, null, null);
    }

    /// <summary>Records the full text returned by the document reader.</summary>
    /// <param name="call">The originating function call.</param>
    /// <param name="text">The tool's full text result, including empty documents.</param>
    public static ToolExecution FromText(FunctionCall call, string text)
    {
        RequireTool(call, ToolNames.READ_FILE);
        return new(call, text, null, null);
    }

    /// <summary>Records structured table output and a short trace of the operation that produced it.</summary>
    /// <param name="call">The table function that ran.</param>
    /// <param name="output">The full result returned to the model.</param>
    /// <param name="summary">The observed sheet, range or row counts.</param>
    public static ToolExecution FromTable(FunctionCall call, string output, string summary)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        if (call.Name is not (ToolNames.TABLE_LIST or ToolNames.TABLE_READ or ToolNames.TABLE_QUERY or ToolNames.TABLE_JOIN))
        {
            throw new ArgumentException("Table results must belong to a table tool.", nameof(call));
        }

        return new ToolExecution(call, output, null, null) { TableSummary = summary };
    }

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
        return new ToolExecution(call, output, null, null) { TableSummary = summary, Comparison = comparison };
    }

    /// <summary>Records the array paths and fields discovered in a JSON document.</summary>
    /// <param name="call">The originating array listing call.</param>
    /// <param name="output">The bounded listing returned to the model.</param>
    /// <param name="index">The source of the listed record arrays.</param>
    public static ToolExecution FromJsonList(FunctionCall call, string output, JsonRecordIndex index)
    {
        RequireTool(call, ToolNames.JSON_LIST);
        ArgumentNullException.ThrowIfNull(index);
        return new ToolExecution(call, output, null, null) { ListedArrays = index };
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
        return new ToolExecution(call, output, null, null) { Query = query, QueryResult = result };
    }

    /// <summary>Gets the worksheet SQL statement and its sources.</summary>
    public WorksheetQuery? Query { get; private init; }
    /// <summary>Gets the observed SQL result.</summary>
    public WorksheetQueryResult? QueryResult { get; private init; }

    /// <summary>Gets the ranked changes produced by a successful comparison.</summary>
    public TableComparison? Comparison { get; private init; }

    /// <summary>Gets the table operation shown in the terminal trace.</summary>
    public string? TableSummary { get; private init; }

    /// <summary>Records the section and matching passage returned from a Word document.</summary>
    /// <param name="call">The originating DOCX lookup.</param>
    /// <param name="excerpt">The bounded result.</param>
    public static ToolExecution FromWord(FunctionCall call, string excerpt)
    {
        RequireTool(call, ToolNames.DOCX_FIND);
        return new ToolExecution(call, excerpt, null, null);
    }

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

        return new ToolExecution(call, excerpt, null, null);
    }

    /// <summary>Supplies pixels and a display-safe description of a successful image inspection.</summary>
    /// <param name="call">The originating image inspection.</param>
    /// <param name="image">The bounded JPEG sent to the model.</param>
    public static ToolExecution FromImage(FunctionCall call, ImagePreview image)
    {
        RequireTool(call, ToolNames.INSPECT_IMAGE);
        ArgumentNullException.ThrowIfNull(image);
        string summary = $"JPEG preview · {image.Width} × {image.Height} px · {image.Jpeg.Length} bytes";
        return new ToolExecution(call, summary, null, null) { Image = image };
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
        return new ToolExecution(call, lookup.Output, null, null) { Entity = lookup, DocumentSource = lookup.Source };
    }

    /// <summary>Records the grouped, cited statements returned by a two-hop Wikidata read.</summary>
    /// <param name="call">The originating function call.</param>
    /// <param name="path">The actual traversal, including unread branches.</param>
    public static ToolExecution FromEntityPath(FunctionCall call, EntityPathResult path)
    {
        RequireTool(call, ToolNames.ENTITY_PATH);
        ArgumentNullException.ThrowIfNull(path);
        return new ToolExecution(call, path.Output, null, null) { EntityPath = path, DocumentSource = path.Sources[0] };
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
        return new ToolExecution(call, output, null, read?.Error)
        {
            Resolution = resolution, Entity = read?.Entity, EntityPath = read?.EntityPath,
            DocumentSource = read?.DocumentSource
        };
    }

    /// <summary>Gets the name resolution returned before any Wikidata statements.</summary>
    public EntityResolution? Resolution { get; private init; }

    /// <summary>Gets the evidence collected by a two-hop Wikidata read.</summary>
    public EntityPathResult? EntityPath { get; private init; }

    /// <summary>Gets the evidence returned by a successful Wikidata lookup.</summary>
    public EntityLookupResult? Entity { get; private init; }

    /// <summary>Records the excerpts returned by the cross-document search.</summary>
    /// <param name="call">The originating evidence_find call.</param>
    /// <param name="result">The matching lines or pages from the available sources.</param>
    public static ToolExecution FromEvidence(FunctionCall call, EvidenceSearchResult result)
    {
        RequireTool(call, ToolNames.EVIDENCE_FIND);
        ArgumentNullException.ThrowIfNull(result);
        return new ToolExecution(call, result.Output, null, null) { Search = result };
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
        return new ToolExecution(call, output, null, null) { Conversion = result };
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
        return new ToolExecution(call, output, null, null) { Time = result };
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
        return new(call, value.Value.ToString(CultureInfo.InvariantCulture), value, null);
    }

    /// <summary>Records a tool failure the model may correct on a subsequent turn.</summary>
    /// <param name="call">The originating function call.</param>
    /// <param name="error">The failure reason.</param>
    public static ToolExecution Failed(FunctionCall call, string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new(call, $"Tool error: {error}", null, error);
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
        result.Checkpoint = checkpoint;
        return result;
    }

    /// <summary>Gets the local observation attached to this result.</summary>
    public TaskCheckpoint? Checkpoint { get; private set; }

    private static void RequireTool(FunctionCall call, string name)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (call.Name != name)
        {
            throw new ArgumentException($"This result requires a {name} call.", nameof(call));
        }
    }

    /// <summary>Gets the originating call.</summary>
    public FunctionCall Call { get; }
    /// <summary>Gets the full text returned to the model.</summary>
    public string Output { get; }
    /// <summary>Gets the executed equation, when successful.</summary>
    public Calculation? Calculation { get; }
    /// <summary>Gets the reason for a failed attempt.</summary>
    public string? Error { get; }

    private const int MAX_TRANSCRIPT_CHARACTERS = 4096;
}
