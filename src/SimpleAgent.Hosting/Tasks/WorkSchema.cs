using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>Planning hints derived from approved snapshots, separate from observations used as evidence.</summary>
/// <param name="Document">Approved basename.</param>
/// <param name="Pages">Number of PDF pages.</param>
/// <param name="SignedPage">Unique current signed page when labelled.</param>
/// <param name="Sheets">Bounded workbook or CSV structure.</param>
/// <param name="Fields">Distinct category and condition pairs mentioned by the question.</param>
/// <param name="Structure">Recognized text or binary layout.</param>
internal sealed record WorkSchema(string Document, int? Pages, int? SignedPage, ImmutableArray<WorkSheet> Sheets,
    ImmutableArray<WorkRecordFilter> Fields, string Structure)
{
    internal static ImmutableArray<WorkSchema> Discover(WorkItem item, IReadOnlyList<Attachment> files)
    {
        if (WorkConstraints.Read(item) is not { } constraints || item.KnowledgeCount != 0
            || item.Skill is not null || !item.Notes.IsEmpty || item.UseWorkflow || files.Count != item.Files.Length
            || !files.Select(file => file.Name).SequenceEqual(WorkDocuments.Names(item)))
        {
            return [];
        }
        return [.. files.Take(MAX_FILES).Select(file => Describe(file, constraints, item.Goal))];
    }

    private static WorkSchema Describe(Attachment file, WorkConstraints constraints, string goal)
    {
        string? Label(string raw)
        {
            string label = raw.Trim();
            return _label.IsMatch(label) && (_headers.Contains(label) || constraints.Mentions(label))
                ? label : null;
        }
        WorkColumn Column(TableSheet sheet, int index)
        {
            var cells = Enumerable.Range(1, Math.Min(sheet.Rows, MAX_ROWS)).Skip(1)
                .Select(row => sheet.At(row, index)).Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
            string type = cells.Length == 0 ? EMPTY : cells.All(value => decimal.TryParse(value, NUMBER,
                CultureInfo.InvariantCulture, out _)) ? NUMERIC : cells.All(value =>
                    CodedRecord.Parse(value) is not null)
                ? CODED : TEXT;
            return new(index, sheet.Rows == 0 ? null : Label(sheet.At(1, index)), type);
        }
        var sheets = file.Sheets.Take(MAX_SHEETS).Select((sheet, i) => new WorkSheet(i + 1,
            Label(sheet.Name), sheet.Rows, [.. Enumerable.Range(1, Math.Min(sheet.Columns, MAX_COLUMNS))
                .Select(column => Column(sheet, column))])).ToImmutableArray();
        var rows = Rows(file, goal).Where(line => line.Length <= MAX_LINE).Select(CodedRecord.Parse)
            .OfType<CodedRecord>().ToArray();
        var fields = rows.Where(row => _label.IsMatch(row.Category) && _label.IsMatch(row.Condition)
                && constraints.Mentions(row.Category) && constraints.Mentions(row.Condition))
            .Select(row => new WorkRecordFilter(row.Category, row.Condition)).Distinct().Take(MAX_FIELDS);
        string structure = file.Pdf is not null ? PDF : !sheets.IsEmpty ? TABLE
            : rows.Length > 0 ? CODED : file.HasText ? TEXT : OTHER;
        return new(file.Name, file.Pdf?.PageCount, file.Pdf?.CurrentSignedPage, sheets, [.. fields], structure);
    }

    private static IEnumerable<string> Rows(Attachment file, string goal)
    {
        if (file.Pdf is { } pdf)
        {
            if (pdf.CurrentSignedPage is null && (pdf.PageCount != 1
                || DocumentRecords.RequiresCurrentSignedPage(goal)))
            {
                return [];
            }
            return DocumentRecords.Read(ToolNames.PDF_READ_PAGE, pdf.ReadPage(pdf.CurrentSignedPage ?? 1, 0))
                .Take(MAX_ROWS);
        }
        if (!file.Sheets.IsEmpty)
        {
            return from sheet in file.Sheets.Take(MAX_SHEETS)
                   from column in Enumerable.Range(1, Math.Min(sheet.Columns, MAX_COLUMNS))
                   where sheet.Rows > 0 && sheet.At(1, column).Equals(RECORD, StringComparison.OrdinalIgnoreCase)
                   from row in Enumerable.Range(1, Math.Min(sheet.Rows, MAX_ROWS)).Skip(1)
                   select sheet.At(row, column);
        }
        if (!file.HasText)
        {
            return [];
        }
        var content = file.Content;
        int length = Math.Min(content.Length, MAX_TEXT);
        var lines = content[..length].ReplaceLineEndings(LF).Split(LINE_END);
        return (length == content.Length ? lines : lines.SkipLast(1)).Take(MAX_ROWS);
    }

    private const int MAX_FILES = 8;
    private const int MAX_ROWS = 64;
    private const int MAX_SHEETS = 3;
    private const int MAX_COLUMNS = 12;
    private const int MAX_FIELDS = 6;
    private const int MAX_LINE = 512;
    private const int MAX_TEXT = 16384;
    private const char LINE_END = '\n';
    private const string LF = "\n";
    private const string RECORD = "Record";
    private const string TEXT = "text";
    private const string NUMERIC = "number";
    private const string EMPTY = "empty";
    private const string CODED = "code | category | condition | value";
    private const string PDF = "pdf";
    private const string TABLE = "table";
    private const string OTHER = "other";
    private const NumberStyles NUMBER = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
    private static readonly Regex _label = new(@"\A\p{L}[\p{L}\p{N} _-]{0,39}\z", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> _headers = new(StringComparer.OrdinalIgnoreCase)
    {
        RECORD, "Ledger", "Code", "Category", "Status", "Condition", "Value", "Name", "Date", "Amount", "Id"
    };
}
