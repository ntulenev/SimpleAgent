using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace SimpleAgent.Hosting;

/// <summary>Checks that paired operand reads retain an explicitly repeated subject.</summary>
internal static class WorkSubject
{
    internal static string? RepeatedName(string question)
    {
        var names = _subject.Matches(question).Select(match => match.Groups[NAME].Value).ToArray();
        return names is [var first, var second] && first.Equals(second, StringComparison.OrdinalIgnoreCase)
            ? first : null;
    }

    internal static void Validate(WorkItem item, ImmutableArray<string> steps, string? subject)
    {
        if (subject is null || !item.Results.IsEmpty
            || steps.Length != PAIRED_STEPS || WorkFormula.Parse(item, steps, FORMULA) is not { } formula
            || !UsesBothReads(formula) || WorkDocuments.Binding(item, steps[0]) is null
            || WorkDocuments.Binding(item, steps[1]) is null)
        {
            return;
        }

        for (int i = 0; i < FORMULA; i++)
        {
            var text = steps[i][(steps[i].IndexOf(END_BINDING, StringComparison.Ordinal) + END_BINDING.Length)..];
            bool present = char.IsUpper(subject[0])
                ? WorkConstraints.Words(text).Contains(subject, StringComparer.OrdinalIgnoreCase)
                : WorkConstraints.Contains(text, subject);
            if (!present)
            {
                throw WorkPlanIssue.Invalid(MISSING, "Repeat the shared subject in each operand read.", i + 1);
            }
        }
    }

    private static bool UsesBothReads(WorkFormula formula) =>
        WorkFact.References(1).Contains(formula.Left) && WorkFact.References(SECOND_READ).Contains(formula.Right)
        || WorkFact.References(SECOND_READ).Contains(formula.Left) && WorkFact.References(1).Contains(formula.Right);

    internal const string MISSING = "read_subject";
    private const int PAIRED_STEPS = 4;
    private const int FORMULA = 2;
    private const int SECOND_READ = 2;
    private const string END_BINDING = "] ";
    private const string NAME = "name";
    private static readonly Regex _subject = new(
        @"\b(?:(?<name>\p{Lu}[\p{L}-]+)['’]s\b|(?i:for|to|from|для)\s+(?<name>\p{Lu}[\p{L}-]+)\b)",
        RegexOptions.CultureInvariant);
}
