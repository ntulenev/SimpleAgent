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
    public Toolbox(TranscriptionClient transcription, IReportWriter? reports)
    {
        ArgumentNullException.ThrowIfNull(transcription);
        _transcription = transcription;
        _reports = reports;
    }

    internal static IEnumerable<object> Definitions(AgentTask task) => task.Tools.Select<string, object>(name =>
        name switch
        {
            ToolNames.TABLE_LIST or ToolNames.TABLE_READ or ToolNames.TABLE_QUERY => TableFunctions.Definition(name),
            ToolNames.PDF_SEARCH or ToolNames.PDF_READ_PAGE => PdfFunctions.Definition(name,
                task.Attachment!.Pdf!.PageCount),
            ToolNames.TRANSCRIBE_AUDIO => Function(name,
                "Transcribe the attached voice note once with OpenAI. Use the transcript for spoken facts.",
                new Dictionary<string, object>(), []),
            ToolNames.INSPECT_IMAGE => Function(name,
                "Inspect the attached picture. Returns its pixels once as a low-detail preview.",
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
    public ToolExecution Execute(FunctionCall call, Attachment? attachment)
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

            return call.Name switch
            {
                ToolNames.PDF_SEARCH or ToolNames.PDF_READ_PAGE when attachment?.Pdf is { } pdf =>
                    PdfFunctions.Execute(call, args, pdf),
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
    public async Task<ToolExecution> ExecuteAsync(FunctionCall call, Attachment? attachment, AttachmentAllowance allowance,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(allowance);
        token.ThrowIfCancellationRequested();
        if (call.Name != ToolNames.TRANSCRIBE_AUDIO)
        {
            return Execute(call, attachment);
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

    internal static object Function(string name, string description, object properties, string[] required) =>
        new
        {
            type = "function",
            name,
            description,
            strict = true,
            parameters = new { type = "object", properties, required, additionalProperties = false }
        };

    private readonly TranscriptionClient? _transcription;
    private readonly IReportWriter? _reports;
    private static readonly Dictionary<string, ArithmeticOperation> Operations =
        Enum.GetValues<ArithmeticOperation>().ToDictionary(operation => operation.ToString().ToLowerInvariant());
}
