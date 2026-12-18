using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SimpleAgent.Models.Tasks;

namespace SimpleAgent.Hosting;

/// <summary>Renders a final answer by inserting committed facts and generating their citations locally.</summary>
internal static class WorkTemplate
{
    internal static bool IsTemplateField(string? name) => name is TEMPLATE or DECISION;

    internal static bool Available(WorkItem item, int step) =>
        item.Validate && step == item.Steps.Length && item.Evidence.Any(entry => !entry.Facts.IsEmpty);

    internal static WorkDraft? Render(WorkItem item, string response, WorkEvidence evidence)
    {
        if (!Available(item, evidence.Step))
        {
            return null;
        }
        try
        {
            using var json = JsonDocument.Parse(response);
            var root = json.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(DECISION, out var decision))
            {
                return Decide(item, root, decision, evidence);
            }
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != FIELD_COUNT
                || !root.TryGetProperty(FULFILLED, out var done) || done.ValueKind != JsonValueKind.True
                || !root.TryGetProperty(TEMPLATE, out var field) || field.ValueKind != JsonValueKind.String)
            {
                return null;
            }
            string template = field.GetString()!;
            return template.Contains(OPEN) || template.Contains(CLOSE)
                ? Expand(item, template, evidence) : RecoverRows(item, template, evidence);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static WorkDraft? Decide(WorkItem item, JsonElement root, JsonElement decision, WorkEvidence evidence)
    {
        if (root.EnumerateObject().Count() != DECISION_FIELDS || decision.ValueKind != JsonValueKind.String
            || !root.TryGetProperty(FULFILLED, out var done) || done.ValueKind != JsonValueKind.True
            || !root.TryGetProperty(SUPPORT, out var ids) || ids.ValueKind != JsonValueKind.Array
            || ids.GetArrayLength() is < MIN_SOURCES or > MAX_INSERTIONS)
        {
            return null;
        }
        if (ids.EnumerateArray().Any(id => id.ValueKind != JsonValueKind.String))
        {
            return null;
        }
        return BuildDecision(item, decision.GetString()!.Trim(), ids.EnumerateArray().Select(id => id.GetString()!),
            evidence);
    }

    private static WorkDraft? RecoverRows(WorkItem item, string template, WorkEvidence evidence)
    {
        if (template.Length > WorkItem.MAX_RESULT)
        {
            return null;
        }
        var lines = template.ReplaceLineEndings("\n").Split('\n');
        int count = lines.Length - 1;
        if (count is < MIN_SOURCES or > MAX_INSERTIONS)
        {
            return null;
        }
        var byQuote = item.Evidence.SelectMany(entry => entry.Facts)
            .ToLookup(fact => fact.Quote, StringComparer.Ordinal);
        var ids = new List<string>(count);
        foreach (string row in lines.Skip(1))
        {
            var matches = byQuote[row];
            if (matches.Count() != 1)
            {
                return null;
            }
            ids.Add(matches.Single().Id);
        }
        var recovered = evidence with { RecoveredRows = true };
        if (lines[0].Any(char.IsDigit))
        {
            return RecoverCalculation(item, lines[0], ids, recovered);
        }
        return BuildDecision(item, lines[0], ids, recovered);
    }

    private static WorkDraft? RecoverCalculation(WorkItem item, string line, IReadOnlyCollection<string> ids,
        WorkEvidence evidence)
    {
        var prior = item.Evidence[^1];
        if (prior.Step < 1 || prior.Step != item.Results.Length
            || prior.Facts is not [var result]
            || prior.Sources is not [var source] || source.Tool != SimpleAgent.Models.Tools.ToolNames.CALCULATOR
            || source.Key != result.SourceKey || source.Excerpt != result.Quote
            || !line.Equals(RESULT + result.Quote, StringComparison.OrdinalIgnoreCase)
            || WorkFormula.Executed(item, prior) is not { } formula
            || formula.Left == formula.Right || ids.Count != MIN_SOURCES
            || !ids.Contains(formula.Left.Value) || !ids.Contains(formula.Right.Value))
        {
            return null;
        }
        var inputs = item.Evidence.SelectMany(entry => entry.Facts).Where(fact => ids.Contains(fact.Id)).ToArray();
        if (inputs.Length != MIN_SOURCES || inputs[0].SourceKey == inputs[1].SourceKey
            || inputs.Any(input => !item.Evidence.SelectMany(entry => entry.Sources)
                .Any(origin => origin.Key == input.SourceKey && origin.Document)))
        {
            return null;
        }
        string template = line[..RESULT.Length] + OPEN + result.Id + CLOSE
            + string.Concat(ids.Select(id => "\n" + OPEN + id + CLOSE));
        return Expand(item, template, evidence);
    }

    private static WorkDraft? BuildDecision(WorkItem item, string line, IEnumerable<string> ids, WorkEvidence evidence)
    {
        if (string.IsNullOrWhiteSpace(line) || Invalid(line) || line.Any(char.IsControl))
        {
            return null;
        }
        var facts = item.Evidence.SelectMany(entry => entry.Facts).ToDictionary(f => f.Key);
        var sources = item.Evidence.SelectMany(entry => entry.Sources).ToDictionary(source => source.Key);
        var used = new HashSet<SourceId>();
        var claims = new List<WorkClaim>();
        var answer = new StringBuilder(line);
        foreach (string id in ids)
        {
            if (FactId.ParseOrNull(id) is not { } key || !facts.TryGetValue(key, out var fact)
                || !sources.TryGetValue(fact.SourceKey, out var source) || !source.Document || !used.Add(source.Key)
                || !source.Excerpt.Contains(fact.Quote, StringComparison.Ordinal))
            {
                return null;
            }
            claims.Add(WorkClaim.Resolve(line, fact.Quote, source.Key));
            claims.Add(WorkClaim.Resolve(fact.Quote, fact.Quote, source.Key));
            answer.AppendLine().Append(fact.Quote);
        }
        return answer.Length > WorkItem.MAX_RESULT ? null : new WorkDraft(answer.ToString(), evidence with
        {
            Structured = true,
            Fulfilled = true,
            Claims = [.. claims]
        }, string.Empty);
    }

    private static WorkDraft? Expand(WorkItem item, string template, WorkEvidence evidence)
    {
        var facts = item.Evidence.SelectMany(entry => entry.Facts).ToDictionary(f => f.Key);
        var sources = item.Evidence.SelectMany(entry => entry.Sources).ToDictionary(source => source.Key);
        var answer = new StringBuilder();
        var claims = new List<WorkClaim>();
        int start = 0;
        foreach (Match match in _reference.Matches(template))
        {
            string literal = template[start..match.Index];
            if (Invalid(literal) || claims.Count == MAX_INSERTIONS
                || !facts.TryGetValue(new FactId(match.Groups[1].Value), out var fact)
                || !sources.TryGetValue(fact.SourceKey, out var source)
                || !source.Excerpt.Contains(fact.Quote, StringComparison.Ordinal))
            {
                return null;
            }
            answer.Append(literal).Append(fact.Quote);
            claims.Add(WorkClaim.Resolve(fact.Quote, fact.Quote, fact.SourceKey));
            start = match.Index + match.Length;
        }
        string tail = template[start..];
        if (claims.Count == 0 || Invalid(tail) || answer.Length + tail.Length > WorkItem.MAX_RESULT)
        {
            return null;
        }
        return new WorkDraft(answer.Append(tail).ToString(), evidence with
        {
            Structured = true,
            Fulfilled = true,
            Claims = [.. claims]
        }, string.Empty);
    }

    private static bool Invalid(string literal) =>
        literal.Any(c => char.IsDigit(c) || c is OPEN or CLOSE);

    internal const string FORMAT = """
        For a nonnumeric decision followed by supporting rows from different reads, return exactly
        {"decision":"Result: yes","support":["F1.1","F2.1"],"fulfilled":true} using the actual decision and
        saved fact IDs in the requested order. The host appends the full rows. Never join separate quotations.
        Use unknown only for an explicitly unavailable required value when the user allows it.
        If the user requests ambiguous for disagreeing rules, cite both rules and use that decision.
        For a requested name, put only that name after the result label. Never copy a record into the result field.
        For a shared name, choose rows with the same name in each file. Check all conditions on that name.
        Follow each file's name column even when the column order differs.
        Distinguish the shared name from local row labels. If no match is supported, report the gap.
        For a calculated answer based on saved facts, prefer a JSON template instead of the claims envelope.
        Return exactly {"template":"Result: {F3.1}\n{F1.1}\n{F2.1}","fulfilled":true} using actual fact IDs.
        Each placeholder inserts the full saved quote and its citation. Include the required source rows,
        use the calculated fact for the result, and put no digits outside placeholders.
        Cite the exact input facts used in the equation. If the operands are wrong, report a conflict.
        Use wording and line breaks requested by the user. If blocked or missing facts use the regular envelope.

        """;
    private const string RESULT = "Result: ";
    private const string DECISION = "decision";
    private const string SUPPORT = "support";
    private const int MIN_SOURCES = 2;
    private const int DECISION_FIELDS = 3;
    private const int FIELD_COUNT = 2;
    private const int MAX_INSERTIONS = 16;
    private const char OPEN = '{';
    private const char CLOSE = '}';
    private const string FULFILLED = "fulfilled";
    private const string TEMPLATE = "template";
    private static readonly Regex _reference = new(@"\{(F[1-8]\.[1-8])\}", RegexOptions.NonBacktracking);
}
