using SimpleAgent.Models.Tasks;
using System.Text.RegularExpressions;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>Builds a requested three-line result only when saved observations determine a unique answer.</summary>
internal static class WorkFinalizer
{
    internal static bool Unsupported(string goal) => _unsupported.IsMatch(goal.Split(LINE_END)[0]);

    internal static bool Requested(string goal) => goal.Contains(LABEL, StringComparison.OrdinalIgnoreCase)
        && _lines.IsMatch(goal) && !Unsupported(goal);

    internal static WorkDraft? Render(WorkItem item)
    {
        if (item.Results.Length + 1 != item.Steps.Length || item.Results.Length != item.Evidence.Length
            || item.Evidence.Length < PAIR || item.Files.Length != PAIR || item.PendingDraft is not null
            || item.KnowledgeCount != 0 || item.Skill is not null || !item.Notes.IsEmpty || !item.Replies.IsEmpty
            || item.UseWorkflow || WorkConstraints.Read(item) is not { } constraints
            || !Requested(item.Goal)
            || item.Evidence.Any(entry => !entry.Structured || !entry.Fulfilled || entry.NeedsLookup
                || !entry.Questions.IsEmpty || !entry.Conflicts.IsEmpty || !entry.Assumptions.IsEmpty))
        {
            return null;
        }
        var files = WorkDocuments.Names(item).OrderBy(name => DocumentRecords.Position(item.Goal, name)).ToArray();
        if (files.Any(name => DocumentRecords.Position(item.Goal, name) < 0))
        {
            return null;
        }
        var pairs = (from first in Candidates(item, constraints, files[0])
                     from second in Candidates(item, constraints, files[1])
                     where constraints.Result != WorkResultKind.Name
                         || first.Row.Value.Equals(second.Row.Value, StringComparison.OrdinalIgnoreCase)
                     select (first, second)).Take(MULTIPLE).ToArray();
        if (pairs is not [var pair] || pair.first.Fact is not { } left || pair.second.Fact is not { } right)
        {
            return null;
        }
        var a = pair.first.Row;
        var b = pair.second.Row;
        var evidence = new WorkEvidence { Step = item.Steps.Length, RenderedLocally = true };
        string? value = null;
        WorkFact? result = null;
        if (item.Evidence.Length > PAIR)
        {
            if (constraints.Result != WorkResultKind.Integer || Calculation(item, constraints) is not { } calculated)
            {
                return null;
            }
            result = calculated;
            value = calculated.Quote;
        }
        else if (a.Unavailable || b.Unavailable)
        {
            value = constraints.AllowUnknown ? UNKNOWN : null;
        }
        else
        {
            bool equal = CodedRecord.EqualValues(a.Value, b.Value);
            value = constraints.Result switch
            {
                WorkResultKind.Name => a.Value,
                WorkResultKind.Equality => equal ? YES : NO,
                _ when constraints.AllowAmbiguous => equal ? a.Value : AMBIGUOUS,
                _ => null
            };
        }
        if (value is null || value.Any(char.IsControl) || value.Length == 0)
        {
            return null;
        }
        List<WorkClaim> claims = [];
        if (result is not null)
        {
            claims.Add(WorkClaim.Resolve(value, value, result.SourceKey));
        }
        claims.Add(WorkClaim.Resolve(left.Quote, left.Quote, left.SourceKey));
        claims.Add(WorkClaim.Resolve(right.Quote, right.Quote, right.SourceKey));
        string answer = RequestedResult.RenderReport(PREFIX, value, left.Quote, right.Quote);
        var draft = new WorkDraft(answer, evidence with
        {
            Structured = true,
            Fulfilled = true,
            Claims = [.. claims]
        }, string.Empty);
        return WorkValidation.Inspect(item, draft).Kind == WorkFindingKind.Accept ? draft : null;
    }

    private static IEnumerable<WorkRow> Candidates(WorkItem item, WorkConstraints constraints, string name) =>
        item.Evidence.Take(PAIR).SelectMany(entry => WorkRow.Read(item, entry))
            .Where(record => record.Document == name && record.Matches(constraints));

    private static WorkFact? Calculation(WorkItem item, WorkConstraints constraints)
    {
        int count = item.Evidence.Length - PAIR;
        if (count != (constraints.Dividend.HasValue ? CHAIN : 1))
        {
            return null;
        }
        for (int i = PAIR; i < item.Evidence.Length; i++)
        {
            var step = item.Evidence[i];
            if (WorkFormula.Executed(item, step) is not { } formula
                || step.Facts is not [var fact] || step.Sources is not [var source]
                || source.Tool != ToolNames.CALCULATOR || source.Key != fact.SourceKey || source.Excerpt != fact.Quote
                || formula.Evaluate(item)?.Answer != fact.Quote || formula.Left == formula.Right)
            {
                return null;
            }
            if (constraints.Dividend is { } op && (i == PAIR ? formula.Operation != op
                : formula.Operation != ArithmeticOperation.Divide || formula.Left != FactId.Create(i, 1)))
            {
                return null;
            }
        }
        return item.Evidence[^1].Facts[0];
    }

    private const char LINE_END = '\n';
    private const int PAIR = 2;
    private const int MULTIPLE = 2;
    private const int CHAIN = 2;
    private const string LABEL = "Result: <answer>";
    private const string PREFIX = "Result:";
    private const string YES = "yes";
    private const string NO = "no";
    private const string AMBIGUOUS = "ambiguous";
    private const string UNKNOWN = "unknown";
    private const RegexOptions OPTIONS = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
    private static readonly Regex _lines = new(@"\b(?:three|3) (?:plain )?lines\b", OPTIONS);
    private static readonly Regex _unsupported = new(
        @"\b(?:except|exclude|not|never|without|instead|unless|ignore|explain|justify|review)\b", OPTIONS);
}
