using System.Text.RegularExpressions;

namespace SimpleAgent.Models.Tools;

/// <summary>Matches exact records against complete PDF lines and individual spreadsheet cells.</summary>
public static class DocumentRecords
{
    /// <summary>Finds the position of an explicit request for a verbatim record from a named file.</summary>
    /// <param name="question">User instruction containing the requested file order.</param>
    /// <param name="file">Exact name of the attached file.</param>
    public static int Position(string question, string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(question);
        foreach (Match match in _request.Matches(question))
        {
            var rest = question.AsSpan(match.Index + match.Length);
            if (rest.StartsWith(file, StringComparison.OrdinalIgnoreCase)
                && (rest.Length == file.Length || !char.IsLetterOrDigit(rest[file.Length])))
            {
                return match.Index;
            }
        }
        return -1;
    }

    /// <summary>Returns complete PDF lines from an observed page excerpt.</summary>
    /// <param name="tool">Reader that produced the output.</param>
    /// <param name="output">Observed passage. Spreadsheet records are supplied by the table reader.</param>
    public static IEnumerable<string> Read(string tool, string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(tool);
        if (tool == ToolNames.PDF_READ_PAGE)
        {
            string[] lines = output.Split('\n');
            int first = lines[0].Contains(FIRST_OFFSET, StringComparison.Ordinal) ? 1 : CONTINUATION_START;
            int end = lines[0].EndsWith(END, StringComparison.Ordinal) ? lines.Length : lines.Length - 1;
            return lines.Take(end).Skip(first).Where(line => line.Length > 0);
        }
        return [];
    }

    /// <summary>Returns complete lines or cells without search snippets or partial tails.</summary>
    /// <param name="tool">Reader that observed the document.</param>
    /// <param name="text">Bounded output of the successful read.</param>
    /// <param name="cells">Complete cells retained by the workbook reader.</param>
    /// <param name="truncated">Whether the host clipped the output.</param>
    public static IEnumerable<string> Complete(string tool, string text, IEnumerable<string> cells, bool truncated)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(tool);
        if (tool == ToolNames.TABLE_READ)
        {
            return cells;
        }
        IEnumerable<string> lines = tool == ToolNames.READ_FILE
            ? text.ReplaceLineEndings(LF).Split(LINE_END) : Read(tool, text);
        return truncated ? lines.SkipLast(1) : lines;
    }

    /// <summary>Checks for an explicit restriction to the current signed PDF version.</summary>
    /// <param name="question">Original request, before decomposition into individual reads.</param>
    public static bool RequiresCurrentSignedPage(string question)
    {
        ArgumentNullException.ThrowIfNull(question);
        return _current.IsMatch(question);
    }

    private const string LF = "\n";
    private const char LINE_END = '\n';
    private const int CONTINUATION_START = 2;
    private const string FIRST_OFFSET = "offset=0 ";
    private const string END = "end of page";
    private const RegexOptions OPTIONS = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex _current = new(
        @"\b(?:(?:current\s+signed|signed\s+current)\s+(?:page|revision|version|copy|pdf)|" +
        @"(?:текущ|актуальн)\w+\s+подписанн\w+\s+(?:верси|страниц|копи)\w+)\b", OPTIONS);
    private static readonly Regex _request = new(
        @"\b(?:(?:exact|verbatim)(?:\s+[\p{L}-]+){0,3}\s+(?:line|row|record)\s+from|" +
        @"(?:точную|дословную|исходную)(?:\s+[\p{L}-]+){0,3}\s+(?:строку|запись)\s+из)\s+[""`«]?", OPTIONS);
}
