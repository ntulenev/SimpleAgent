using System.Security.Cryptography;
using System.Text.Json;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>A typed record in a bound observation, with a fact only when that exact record was selected.</summary>
/// <param name="Key">Stable identity of the document revision and literal row, independent of extraction order.</param>
/// <param name="Document">Approved filename without its directory.</param>
/// <param name="Source">Observation that contained the complete row.</param>
/// <param name="Quote">Original record text, preserved for citations.</param>
/// <param name="Row">Parsed fields used to filter the observation.</param>
/// <param name="Fact">Selected fact in this step, if present.</param>
internal sealed record WorkRow(string Key, string Document, WorkSource Source, string Quote, WorkRecord Row,
    WorkFact? Fact)
{
    internal static IEnumerable<WorkRow> Read(WorkItem item, WorkEvidence entry) =>
        Enumerate(item, entry).GroupBy(row => row.Key, StringComparer.Ordinal)
            .Select(group => group.OrderByDescending(row => row.Fact is not null)
                .ThenBy(row => row.Source.Truncated).First());

    private static IEnumerable<WorkRow> Enumerate(WorkItem item, WorkEvidence entry)
    {
        if (entry.Step < 1 || entry.Step > item.Steps.Length
            || WorkDocuments.Binding(item, item.Steps[entry.Step - 1]) is not { } name)
        {
            yield break;
        }
        var file = item.Files.Single(input => Path.GetFileName(input.Path) == name);
        foreach (var source in entry.Sources)
        {
            if (!source.Covers(name) || source.Documents is { Length: > 1 }
                || source.Tool == ToolNames.PDF_READ_PAGE && DocumentRecords.RequiresCurrentSignedPage(item.Goal)
                    && !source.CurrentSignedPage)
            {
                continue;
            }
            foreach (string quote in WorkRecord.Lines(source))
            {
                if (WorkRecord.Parse(quote) is not { } record
                    || !source.Excerpt.Contains(quote, StringComparison.Ordinal))
                {
                    continue;
                }
                var fact = entry.Facts.FirstOrDefault(f => f.SourceKey == source.Key && f.Quote == quote);
                byte[] identity = JsonSerializer.SerializeToUtf8Bytes(new[] { name, file.Digest, quote });
                yield return new(Convert.ToHexString(SHA256.HashData(identity)), name, source, quote, record, fact);
            }
        }
    }

    internal bool Matches(WorkConstraints constraints) =>
        constraints.Mentions(Row.Category) && constraints.Mentions(Row.Condition)
        && WorkRecord.Eligible(constraints, Source, Quote);
}
