using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Routes synchronous functions after validating the argument object and resolving document handles.</summary>
public sealed class LocalFunctionDispatcher : ILocalFunctionDispatcher
{
    /// <summary>Builds the local handler map for this host.</summary>
    /// <param name="queries">The optional worksheet query reader.</param>
    /// <param name="reports">The optional authorized report writer.</param>
    public LocalFunctionDispatcher(IWorksheetQueryReader? queries, IReportWriter? reports)
    {
        _handlers = new Dictionary<string, Func<ToolInput, ToolExecution>>(StringComparer.Ordinal)
        {
            [ToolNames.JSON_LIST] = input => TableFunctions.ListArrays(input.Call,
                input.File?.Json ?? throw Unavailable()),
            [ToolNames.DATA_QUERY] = input => DataQueryFunction.Execute(input.Call, input.Arguments, input.File,
                input.Catalog, queries ?? throw Unavailable(), input.Token),
            [ToolNames.TABLE_JOIN] = input => TableJoinFunction.Execute(input.Call, input.Arguments, input.File,
                input.Catalog),
            [ToolNames.TABLE_COMPARE] = input => TableComparisonFunction.Execute(input.Call, input.Arguments,
                input.File, input.Catalog),
            [ToolNames.PDF_SEARCH] = ReadPdf,
            [ToolNames.PDF_READ_PAGE] = ReadPdf,
            [ToolNames.DOCX_FIND] = input => ToolExecution.FromWord(input.Call,
                (input.File?.Word ?? throw Unavailable()).Find(input.Arguments.Required(JsonFields.QUERY),
                    input.Arguments.GetProperty(OCCURRENCE_KEY).GetInt32())),
            [ToolNames.INSPECT_IMAGE] = input => ToolExecution.FromImage(input.Call,
                input.File?.Image ?? throw Unavailable()),
            [ToolNames.WRITE_REPORT] = input => ToolExecution.FromReport(input.Call,
                (reports ?? throw Unavailable()).Write(input.Arguments.Required(JsonFields.MARKDOWN))),
            [ToolNames.EVIDENCE_FIND] = input => ToolExecution.FromEvidence(input.Call,
                (input.Catalog ?? new DocumentCatalog()).FindEvidence(input.Arguments.Required(JsonFields.QUERY),
                    input.File, input.Token)),
            [ToolNames.UNIT_CONVERT] = NativeFunctions.Invoke,
            [ToolNames.DATE_MATH] = input => DateMathFunction.Execute(input.Call, input.Arguments),
            [ToolNames.CALCULATOR] = NativeFunctions.Invoke,
            [ToolNames.READ_FILE] = input => input.File is { HasText: true } file
                ? ToolExecution.FromText(input.Call, file.Content) : throw Unavailable(),
            [ToolNames.TABLE_LIST] = ReadTable,
            [ToolNames.TABLE_READ] = ReadTable,
            [ToolNames.TABLE_QUERY] = ReadTable
        };
    }

    private static ToolExecution ReadPdf(ToolInput input) =>
        PdfFunctions.Execute(input.Call, input.Arguments, input.File?.Pdf ?? throw Unavailable());

    private static ToolExecution ReadTable(ToolInput input) => input.File is { Sheets.IsEmpty: false } file
        ? TableFunctions.Execute(input.Call, input.Arguments, file) : throw Unavailable();

    private static FormatException Unavailable() => new("This tool is unavailable.");

    /// <inheritdoc/>
    public ToolExecution Execute(FunctionCall call, Attachment? attachment, DocumentCatalog? catalog,
        CancellationToken token = default, bool requireTextHandle = false)
    {
        ArgumentNullException.ThrowIfNull(call);
        try
        {
            using JsonDocument document = ToolArguments.Parse(call.Arguments);
            JsonElement args = document.RootElement;
            if (args.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("Expected a JSON object.");
            }

            bool archivedText = call.Name == ToolNames.READ_FILE && attachment?.Archive is not null;
            if (call.Name == ToolNames.READ_FILE && !archivedText)
            {
                if (args.TryGetProperty(DOCUMENT, out var selected))
                {
                    string value = selected.GetString() ?? throw Unavailable();
                    var handle = DocumentHandle.Parse(value);
                    if (!handle.IsAttachment || attachment?.HasText != true || catalog is null
                        || !catalog.HandlesFor(call.Name, attachment).Contains(handle))
                    {
                        throw new FormatException("Choose a text document listed for this turn.");
                    }
                    attachment = catalog.ResolveFile(handle);
                }
                else if (requireTextHandle)
                {
                    throw new FormatException("Specify the document handle for each read_file call in this batch.");
                }
            }
            if (archivedText || call.Name is ToolNames.PDF_SEARCH or ToolNames.PDF_READ_PAGE or ToolNames.TABLE_LIST
                or ToolNames.TABLE_READ or ToolNames.TABLE_QUERY or ToolNames.JSON_LIST)
            {
                attachment = SelectDocument(call.Name, args, attachment, catalog);
            }

            if ((archivedText && attachment is { Sheets.IsEmpty: false, Json: null }) ||
                !_handlers.TryGetValue(call.Name, out var execute))
            {
                throw Unavailable();
            }

            var result = execute(new ToolInput(call, args, attachment, catalog, token));
            if (attachment is not null && call.Name is ToolNames.READ_FILE or ToolNames.PDF_READ_PAGE
                or ToolNames.PDF_SEARCH or ToolNames.TABLE_READ or ToolNames.TABLE_QUERY or ToolNames.DOCX_FIND
                or ToolNames.JSON_LIST)
            {
                string location = call.Name switch
                {
                    ToolNames.PDF_READ_PAGE => result.Output.Split('\n')[0],
                    ToolNames.TABLE_READ or ToolNames.TABLE_QUERY => result.TableSummary ?? string.Empty,
                    _ => string.Empty
                };
                result = result.WithDocument(attachment.Name, location);
            }
            if (SupportsTextCheck(call.Name) && attachment is not null)
            {
                string source = args.TryGetProperty(DOCUMENT, out var handle)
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

    internal static ToolExecution CheckText(ToolExecution result, JsonElement args, string source)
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

    private static Attachment? SelectDocument(string tool, JsonElement args, Attachment? local,
        DocumentCatalog? catalog)
    {
        var allowed = tool is ToolNames.PDF_SEARCH or ToolNames.PDF_READ_PAGE
            ? catalog?.HandlesFor(tool, local) : null;
        if (!args.TryGetProperty(DOCUMENT, out var selected))
        {
            return allowed?.Any(handle => handle.IsAttachment) == true
                || catalog is { Count: > 0 } or { MemberCount: > 0 }
                ? throw new FormatException("Choose a document handle from the available tools.")
                : local;
        }

        string name = selected.GetString() ?? throw new FormatException("Expected a document handle.");
        var handle = DocumentHandle.Parse(name);
        if (allowed is not null && (handle.IsAttachment || handle == DocumentHandle.Local)
            && !allowed.Contains(handle))
        {
            throw new FormatException("Choose a PDF handle listed for this turn.");
        }
        return handle == DocumentHandle.Local ? local :
            catalog?.ResolveFile(handle) ?? throw new FormatException("Unknown web document handle.");
    }

    private const string DOCUMENT = "document";
    private const string EXPECTED_TEXT = "expected_text";
    private readonly IReadOnlyDictionary<string, Func<ToolInput, ToolExecution>> _handlers;

    private const string OCCURRENCE_KEY = "occurrence";
}
