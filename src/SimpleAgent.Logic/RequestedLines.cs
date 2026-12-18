using System.Text.RegularExpressions;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Logic;

/// <summary>Verifies standalone verbatim lines requested from named attachments.</summary>
internal static class RequestedLines
{
    internal static bool Supported(AgentTask task, RunResult draft, ICollection<string> records, bool unique = false,
        bool unordered = false)
    {
        var files = task.Files.IsEmpty && task.Attachment is { } one ? [one] : task.Files;
        var requests = files.Where(file => file.HasText || file.Pdf is not null || !file.Sheets.IsEmpty)
            .Select(file => (file.Name, Index: DocumentRecords.Position(task.Question, file.Name)))
            .Where(file => file.Index >= 0).OrderBy(file => file.Index).ToArray();
        if (requests.Length == 0)
        {
            return true;
        }

        bool current = DocumentRecords.RequiresCurrentSignedPage(task.Question);
        bool allowHeader = _headerRequest.IsMatch(task.Question);
        string[] answer = Lines(draft.Answer);
        int next = 0;
        foreach (var (name, _) in requests)
        {
            bool signed = current && files.Any(file => file.Name == name && file.Pdf is not null);
            var candidates = draft.Executions.Where(read => read.Error is null && read.DocumentName == name
                && (!signed || read.CurrentSignedPage))
                .SelectMany(read =>
                {
                    var lines = DocumentRecords.Complete(read.Call.Name, read.Output, read.Cells, truncated: false);
                    return read.Call.Name == ToolNames.READ_FILE ? DataLines(lines, allowHeader) : lines;
                })
                .ToHashSet(StringComparer.Ordinal);
            int found = Array.FindIndex(answer, unordered ? 0 : next, candidates.Contains);
            if (unordered && answer.Count(candidates.Contains) != 1)
            {
                return false;
            }
            if (found < 0 || unique && CodedRecord.Parse(answer[found]) is { } selected
                && candidates.Count(line => CodedRecord.Parse(line) is { } row && row.SameField(selected)) != 1)
            {
                return false;
            }
            if (RequestedResult.IsRequested(task.Question) && CodedRecord.Parse(answer[found]) is { } record
                && !RecordSelection.Eligible(record, candidates.Select(CodedRecord.Parse).OfType<CodedRecord>(),
                    RecordSelection.Words(task.Question.Split(LINE_END)[0]), _allowsMissing.IsMatch(task.Question)))
            {
                return false;
            }
            records.Add(answer[found]);
            next = found + 1;
        }
        return true;
    }

    private static IEnumerable<string> DataLines(IEnumerable<string> output, bool allowHeader)
    {
        var lines = output.Select(line => line.Trim()).Where(line => line.Length > 0).ToArray();
        if (!allowHeader && lines.Length > 1)
        {
            var fields = lines[0].Split([PIPE, TAB], StringSplitOptions.TrimEntries);
            if (fields.Length > 1 && fields.Any(field => _column.IsMatch(field)))
            {
                return lines.Skip(1);
            }
        }
        return lines;
    }

    private static string[] Lines(string text) => text.ReplaceLineEndings()
        .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private const char LINE_END = '\n';
    private const char PIPE = '|';
    private const char TAB = '\t';
    private const RegexOptions OPTIONS = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
        | RegexOptions.NonBacktracking;
    private static readonly Regex _allowsMissing = new(@"\b(or unknown|или неизвестно|or ambiguous|или неоднозначно)\b",
        OPTIONS);
    private static readonly Regex _headerRequest = new(@"\b(headers?|заголов\w*)\b", OPTIONS);
    private static readonly Regex _column = new(
        @"(?:^|\s)name$|^(?:measure|record|название|имя|наименование|показатель)(?:\s|$)", OPTIONS);
}
