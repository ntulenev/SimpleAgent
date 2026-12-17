using SimpleAgent.Models.Tasks;
using System.Text.RegularExpressions;

namespace SimpleAgent.Hosting;

/// <summary>Checks a requested name against the identity fields of cited records across documents.</summary>
internal static class WorkEntities
{
    internal static bool Supported(string goal, WorkDraft draft, string[] required,
        IReadOnlyDictionary<SourceId, WorkSource> sources)
    {
        if (required.Length < MIN_DOCUMENTS || !_selection.IsMatch(goal) || !_name.IsMatch(goal))
        {
            return true;
        }

        var rows = draft.Evidence.Claims.Select(claim => (Source: sources[claim.SourceKey!], claim.Quote))
            .Where(row => required.Any(row.Source.Covers)).Distinct().ToArray();
        string[] answer = Lines(draft.Answer);
        string name = _prefix.Replace(answer[0], string.Empty).Trim();
        if (name.Length == 0)
        {
            return false;
        }
        if (rows.Any(row => HasNameHeader(Lines(row.Source.Excerpt)[0])))
        {
            return rows.All(row => MatchesNamedColumn(row.Source.Excerpt, row.Quote, name))
                && answer.Skip(1).Where(IsRecord).All(line => rows.Any(row => row.Quote.Trim(SPACE) == line));
        }
        if (required.Any(file => !rows.Any(row => row.Source.Covers(file) &&
            Lines(row.Source.Excerpt).Any(line => Fields(line) is not null))))
        {
            return true;
        }
        bool first = true;
        bool last = true;
        foreach (var (source, quote) in rows)
        {
            if (Fields(quote) is not { } fields
                || !Lines(source.Excerpt).Contains(quote.Trim(SPACE), StringComparer.Ordinal))
            {
                return false;
            }
            first &= name.Equals(fields[0], StringComparison.OrdinalIgnoreCase);
            last &= name.Equals(fields[^1], StringComparison.OrdinalIgnoreCase);
        }
        return (first || last) && answer.Skip(1).Where(line => Fields(line) is not null)
            .All(line => rows.Any(row => row.Quote.Trim(SPACE) == line));
    }

    private static bool IsRecord(string line) => line.Contains(SEPARATOR) || line.Contains(TAB);

    private static bool HasNameHeader(string header) => IsRecord(header)
        && header.Split([SEPARATOR, TAB], StringSplitOptions.TrimEntries).Any(field => _column.IsMatch(field));

    private static bool MatchesNamedColumn(string excerpt, string quote, string name)
    {
        var lines = Lines(excerpt);
        string header = lines[0];
        if (!HasNameHeader(header) || header.Contains(SEPARATOR) && header.Contains(TAB)
            || !lines.Skip(1).Contains(quote.Trim(SPACE), StringComparer.Ordinal))
        {
            return false;
        }
        char separator = header.Contains(TAB) ? TAB : SEPARATOR;
        var columns = header.Split(separator, StringSplitOptions.TrimEntries);
        var values = quote.Split(separator, StringSplitOptions.TrimEntries);
        var names = columns.Index().Where(column => _column.IsMatch(column.Item)).ToArray();
        return names is [var identity] && columns.Length == values.Length
            && name.Equals(values[identity.Index], StringComparison.OrdinalIgnoreCase);
    }

    private static string[] Lines(string text) => text.Trim(SPACE, CR, LF).ReplaceLineEndings()
        .Split(Environment.NewLine).Select(line => line.Trim(SPACE)).ToArray();

    private static string[]? Fields(string text)
    {
        var fields = text.Split(SEPARATOR, StringSplitOptions.TrimEntries);
        return fields.Length == COLUMN_COUNT && fields.All(field => field.Length > 0) ? fields : null;
    }

    private const int MIN_DOCUMENTS = 2;
    private const int COLUMN_COUNT = 3;
    private const char SPACE = ' ';
    private const char CR = '\r';
    private const char LF = '\n';
    private const char TAB = '\t';
    private const char SEPARATOR = '|';
    private const RegexOptions OPTIONS = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
        | RegexOptions.NonBacktracking;
    private static readonly Regex _selection = new(@"\b(which|who|како[йея]|кто|какую)\b", OPTIONS);
    private static readonly Regex _name = new(@"\b(name|название|имя|наименование)\b", OPTIONS);
    private static readonly Regex _column = new(@"(?:^|\s)name$|^(?:название|имя|наименование)(?:\s|$)", OPTIONS);
    private static readonly Regex _prefix = new(@"^(result|answer|результат|ответ)\s*:\s*", OPTIONS);
}
