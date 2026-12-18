using System.Collections.Immutable;
using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;

namespace SealBot;

/// <summary>Freezes retrieval activity and attribution for one live chat answer.</summary>
/// <param name="Usage">Library attempts and estimated payload tokens.</param>
/// <param name="Steps">Library operations in execution order.</param>
/// <param name="Labels">Reference and provenance labels aligned with the retrieved snapshots.</param>
/// <param name="Citations">Checks of markers in the final answer.</param>
internal sealed record LibraryReport(string Usage, ImmutableArray<string> Steps, ImmutableArray<string> Labels,
    ImmutableArray<LibraryCitation> Citations)
{
    internal static LibraryReport Create(LibraryRetrieval retrieval, ImmutableArray<ToolExecution> calls,
        ImmutableArray<LibraryCitation> citations)
    {
        ArgumentNullException.ThrowIfNull(retrieval);
        var budget = retrieval.Budget;
        var usage = $"Library · {budget.Attempts}/{RetrievalBudget.MAX_ATTEMPTS} attempts · " +
            $"~{budget.Tokens:N0}/{budget.Limit:N0} tool tokens";
        var steps = calls.Where(item => item.Call.Name is ToolNames.LIBRARY_SEARCH or ToolNames.LIBRARY_READ
            or ToolNames.LIBRARY_FOLLOW or ToolNames.LIBRARY_VERIFY)
            .Select(Describe).ToImmutableArray();
        var labels = retrieval.Passages.Select(LibraryExcerpt.At).Select(item =>
        {
            string id = item.Reference;
            string origin = retrieval.Parent(id) is { } parent ? $" via {parent}" : string.Empty;
            bool cited = citations.Any(citation => citation.Reference == id);
            string attribution = cited ? "cited" : "retrieved";
            return $"{id}{origin} · {attribution} · {item.Passage.Document} · {item.Passage.Location}";
        }).ToImmutableArray();
        return new LibraryReport(usage, steps, labels, citations)
        {
            Versions = retrieval.Versions,
            Parents = [.. retrieval.Passages.Select(LibraryExcerpt.At).Select(item => retrieval.Parent(item.Reference))]
        };
    }

    private static string Describe(ToolExecution item)
    {
        if (item.Error is { } error)
        {
            return $"{item.Call.Name} · {error}";
        }
        try
        {
            return DescribeSuccess(item);
        }
        catch (JsonException)
        {
            return $"{item.Call.Name} · Details unavailable";
        }
    }

    private static string DescribeSuccess(ToolExecution item)
    {
        using var args = JsonDocument.Parse(item.Call.Arguments);
        var input = string.Join(" · ", args.RootElement.EnumerateObject().Select(field => field.Value.GetString()));
        if (item.Call.Name == ToolNames.LIBRARY_VERIFY)
        {
            var verdict = JsonSerializer.Deserialize<LibraryVerdict>(item.Output);
            return $"Check {input} · {verdict?.Status}";
        }
        string action = item.Call.Name switch
        {
            ToolNames.LIBRARY_FOLLOW => "Follow",
            ToolNames.LIBRARY_READ => "Read around",
            _ => "Search"
        };
        var hits = JsonSerializer.Deserialize<LibraryExcerpt[]>(item.Output) ?? [];
        string ids = hits.Length == 0 ? "No matches" : string.Join(", ", hits.Select(hit => hit.Reference));
        return $"{action} · {input} → {ids}";
    }

    internal LibraryReport ComparedWith(IReadOnlyDictionary<string, string>? current)
    {
        string Status(int index)
        {
            if (current is null || Versions.IsDefaultOrEmpty || Versions.Length != Labels.Length)
            {
                return "not checked";
            }
            var saved = Versions[index];
            if (!current.TryGetValue(saved.Key, out string? digest))
            {
                return "source unavailable";
            }
            return digest == saved.Digest ? "unchanged" : "source changed";
        }

        return this with { Labels = [.. Labels.Select((label, i) => $"{label} · snapshot · {Status(i)}")] };
    }

    internal ImmutableArray<string?> Parents { get; init; } = [];

    internal ImmutableArray<SourceVersion> Versions { get; init; } = [];

    internal string Summary => Citations.IsEmpty ? "No library quotations cited."
        : string.Join(Environment.NewLine, Citations.Select(item => item.Summary));

    internal bool NeedsReview => Citations.Any(item => item.Verdict.Status != LibraryVerdict.MATCH);
}
