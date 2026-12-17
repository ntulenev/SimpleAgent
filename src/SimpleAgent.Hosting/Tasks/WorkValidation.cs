using SimpleAgent.Models.Tasks;
using System.Globalization;
using Microsoft.Agents.AI.Workflows;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>Routes drafts through a local workflow using content-free labels.</summary>
internal static class WorkValidation
{
    internal static async Task<string> RouteAsync(WorkItem item, WorkDraft draft, CancellationToken token)
    {
        Func<string, string> check = _ => Check(item, draft);
        Func<string, string> decide = reason => reason switch
        {
            ACCEPT => ACCEPT,
            INPUT_MISMATCH => REVIEW,
            _ when WorkReadRepair.CannotRetry(item, reason) => REVIEW,
            _ when item.PendingDraft is not null || !HasBudget(item) || item.State == WorkState.Pausing => REVIEW,
            CONFLICT => REPLAN,
            _ => REPAIR
        };
        var verify = check.BindAsExecutor("validate");
        var route = decide.BindAsExecutor("route");
        var graph = new WorkflowBuilder(verify).AddEdge(verify, route).WithOutputFrom(route).Build();
        await using var completed = await InProcessExecution.RunAsync(graph, "start", cancellationToken: token);
        token.ThrowIfCancellationRequested();
        return completed.OutgoingEvents.OfType<WorkflowOutputEvent>().SingleOrDefault()?.Data as string
            ?? throw new InvalidDataException("Task checks did not produce a decision.");
    }

    internal static bool HasBudget(WorkItem item) => !item.MissingUsage && item.Budget.Requests > 0
        && item.Budget.Tokens > 0 && item.Elapsed < TimeSpan.FromMinutes(item.Limits.MaxMinutes);

    internal static string Check(WorkItem item, WorkDraft draft)
    {
        var evidence = draft.Evidence;
        if (!evidence.Structured)
        {
            return WorkReadRepair.Check(item, evidence) ?? "Missing structured findings";
        }
        if (!evidence.Conflicts.IsEmpty && !RequestedConflict(item, draft))
        {
            return CONFLICT;
        }
        if (!evidence.Questions.IsEmpty)
        {
            return evidence.NeedsLookup ? "Read the assigned file for the current step" : "Unanswered question";
        }
        if (!evidence.Fulfilled)
        {
            return evidence.Step < item.Steps.Length ? "Finish just the current step" : "Goal incomplete";
        }
        if (evidence.Claims.IsEmpty)
        {
            return "Missing claims";
        }
        var sources = item.Evidence.Append(evidence).SelectMany(step => step.Sources).ToDictionary(s => s.Key);
        foreach (var claim in evidence.Claims)
        {
            if (claim.SourceKey is null || !sources.TryGetValue(claim.SourceKey, out var source)
                || !draft.Answer.Contains(claim.Claim, StringComparison.Ordinal))
            {
                return "Unmatched claim or quote";
            }
            if (!WorkQuantities.Supported(claim, source))
            {
                return "Numeric claim differs from evidence";
            }
            if (source.Tool == ToolNames.CALCULATOR && !ContainsNumber(claim.Claim, source.Excerpt))
            {
                return "Calculation mismatch";
            }
        }
        if (evidence.Step == item.Steps.Length && !WorkFormula.InputsCited(item, evidence.Claims))
        {
            return INPUT_MISMATCH;
        }
        if (evidence.Step == item.Steps.Length
            && CalculationRequest.RequiredValue(item.Goal, draft.Answer) is { } expected
            && !evidence.Claims.Any(claim => sources[claim.SourceKey!] is { Tool: ToolNames.CALCULATOR } calculator
                && decimal.TryParse(calculator.Excerpt, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                && value == expected))
        {
            return "Use the calculator and cite its matching result.";
        }
        if (!WorkQuantities.Covered(draft.Answer, evidence.Claims))
        {
            return "Unreported numerical statement";
        }
        var required = WorkDocuments.Required(item, item.Results.Length);
        foreach (string name in required)
        {
            var claims = evidence.Claims.Where(claim => sources[claim.SourceKey!].Covers(name)).ToArray();
            if (claims.Length == 0)
            {
                return $"Missing evidence from {name}";
            }
            if (name.EndsWith(PDF, StringComparison.OrdinalIgnoreCase)
                && DocumentRecords.RequiresCurrentSignedPage(item.Goal)
                && claims.Any(claim => !sources[claim.SourceKey!].CurrentSignedPage))
            {
                return $"Read the unique current signed page of {name} with pdf_read_page";
            }
            if (DocumentRecords.Position(item.Goal, name) >= 0)
            {
                foreach (var claim in claims)
                {
                    var source = sources[claim.SourceKey!];
                    if (source.Tool is ToolNames.TABLE_QUERY or ToolNames.TABLE_LIST)
                    {
                        return $"Use table_read for an exact spreadsheet cell from {name}";
                    }
                    if (source.Tool is ToolNames.PDF_READ_PAGE or ToolNames.TABLE_READ or ToolNames.PDF_SEARCH)
                    {
                        var records = source.Tool == ToolNames.TABLE_READ
                            ? source.Cells : DocumentRecords.Read(source.Tool, source.Excerpt);
                        if (source.Truncated && source.Tool == ToolNames.PDF_READ_PAGE)
                        {
                            records = records.SkipLast(1);
                        }
                        if (!records.Contains(claim.Quote, StringComparer.Ordinal))
                        {
                            return $"Read and cite a complete PDF line or spreadsheet cell from {name}";
                        }
                    }
                }
            }
        }
        if (WorkReadRepair.Check(item, evidence) is { } retry)
        {
            return retry;
        }
        if (evidence.Step == item.Steps.Length && !WorkEntities.Supported(item.Goal, draft, required, sources))
        {
            return ENTITY_MISMATCH;
        }
        if (evidence.Step == item.Steps.Length && WorkConstraints.Read(item) is { } constraints
            && !SelectionSupported(constraints, draft, required, sources))
        {
            return RECORD_MISMATCH;
        }
        if (evidence.Step == item.Steps.Length && !ResultSupported(item.Goal, draft, required, sources))
        {
            return "Give just the requested result in the first field and cite exact records in order.";
        }
        if (evidence.Step == item.Steps.Length && item.Evidence.LastOrDefault() is { } previous
            && previous.Facts.Any(fact => previous.Sources.Any(source => source.Tool == ToolNames.CALCULATOR
                && source.Key == fact.SourceKey) && !evidence.Claims.Any(claim => claim.SourceKey == fact.SourceKey)))
        {
            return "Missing calculated result";
        }
        if (item.Results.Length + 1 == item.Steps.Length && !item.Files.IsEmpty
            && !evidence.Claims.Any(claim => sources[claim.SourceKey!].Document))
        {
            return "Missing document evidence";
        }
        return ACCEPT;
    }

    private static string ResultValue(WorkDraft draft)
    {
        string line = draft.Answer.Split('\n')[0];
        return line[(line.IndexOf(LABEL_END) + 1)..].Trim();
    }

    private static bool RequestedConflict(WorkItem item, WorkDraft draft)
    {
        var evidence = draft.Evidence;
        if (evidence.Step != item.Steps.Length || !evidence.Fulfilled || evidence.NeedsLookup
            || !evidence.Questions.IsEmpty || evidence.Conflicts.Length != 1
            || WorkConstraints.Read(item) is not { AllowAmbiguous: true } constraints
            || !WorkRecord.IsAmbiguous(ResultValue(draft)))
        {
            return false;
        }
        var documents = WorkDocuments.Required(item, item.Results.Length);
        if (documents.Length != PAIR)
        {
            return false;
        }
        var records = new List<string>();
        foreach (string document in documents)
        {
            var rows = (from entry in item.Evidence
                        from fact in entry.Facts
                        from source in entry.Sources
                        where source.Key == fact.SourceKey && source.Covers(document)
                            && evidence.Claims.Any(claim => claim.SourceKey == source.Key && claim.Quote == fact.Quote)
                            && WorkRecord.Lines(source).Contains(fact.Quote, StringComparer.Ordinal)
                            && WorkRecord.Eligible(constraints, source, fact.Quote)
                        select fact.Quote).Distinct().ToArray();
            if (rows is not [var row])
            {
                return false;
            }
            records.Add(row);
        }
        return WorkRecord.Supports(constraints, ResultValue(draft), records);
    }

    private static bool SelectionSupported(WorkConstraints constraints, WorkDraft draft, string[] required,
        IReadOnlyDictionary<SourceId, WorkSource> sources)
    {
        if (required.Length != PAIR || constraints.Result == WorkResultKind.General
            && !constraints.AllowUnknown && !constraints.AllowAmbiguous)
        {
            return true;
        }
        List<string> selected = [];
        foreach (var name in required)
        {
            var claims = draft.Evidence.Claims.Where(claim => sources[claim.SourceKey!].Covers(name)).ToArray();
            if (claims.Any(claim => !WorkRecord.Eligible(constraints, sources[claim.SourceKey!], claim.Quote)))
            {
                return false;
            }
            var quotes = claims.Select(claim => claim.Quote).Distinct().ToArray();
            if (quotes is [var row])
            {
                selected.Add(row);
            }
            else if (quotes.Any(quote => WorkRecord.Parse(quote) is not null))
            {
                return false;
            }
        }
        return WorkRecord.Supports(constraints, ResultValue(draft), selected);
    }

    private static bool ResultSupported(string goal, WorkDraft draft, string[] required,
        IReadOnlyDictionary<SourceId, WorkSource> sources)
    {
        if (!RequestedResult.IsRequested(goal))
        {
            return true;
        }
        var requested = required.Select(name => (Name: name, Index: DocumentRecords.Position(goal, name)))
            .Where(file => file.Index >= 0).OrderBy(file => file.Index);
        var lines = draft.Answer.ReplaceLineEndings("\n").Split('\n',
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        List<string> records = [];
        foreach (var file in requested)
        {
            string? row = lines.Skip(1).FirstOrDefault(line => draft.Evidence.Claims.Any(claim =>
                claim.Quote == line && sources[claim.SourceKey!].Covers(file.Name)));
            if (row is null)
            {
                return false;
            }
            records.Add(row);
        }
        return RequestedResult.Supported(goal, draft.Answer, records);
    }

    private static bool ContainsNumber(string text, string expected)
    {
        foreach (System.Text.RegularExpressions.Match number in _numbers.Matches(text))
        {
            if (number.Value == expected)
            {
                return true;
            }
        }
        return false;
    }

    private const char LABEL_END = ':';
    private const int PAIR = 2;
    internal const string RECORD_MISMATCH =
        "Check each record category and condition against the goal. Compare only the matching result fields.";
    internal const string ENTITY_MISMATCH =
        "Cite complete rows with the same requested name in each name column or matching unlabelled field";
    internal const string INPUT_MISMATCH = "Cite the exact calculation inputs or review the formula";
    private const string PDF = ".pdf";
    private const string NUMBER = @"[-+]?\d+(?:[.,]\d+)?";
    private const string CONFLICT = "Conflicting sources";
    internal const string ACCEPT = "accept";
    internal const string REPAIR = "repair";
    internal const string REPLAN = "replan";
    internal const string REVIEW = "review";
    private static readonly System.Text.RegularExpressions.Regex _numbers = new(NUMBER);
}
