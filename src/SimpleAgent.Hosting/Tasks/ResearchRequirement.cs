using System.Collections.Immutable;

namespace SimpleAgent.Hosting;

/// <summary>One host-defined question or criterion with a stable review position.</summary>
/// <param name="Number">One-based review position.</param>
/// <param name="Kind">Question, goal or completion criterion.</param>
/// <param name="Text">Exact text assessed by the reviewer.</param>
public sealed record ResearchRequirement(int Number, string Kind, string Text)
{
    internal static ImmutableArray<ResearchRequirement> From(WorkItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Research is not { } brief)
        {
            return [];
        }
        var result = ImmutableArray.CreateBuilder<ResearchRequirement>();
        foreach (var question in item.Questions)
        {
            result.Add(new(question.Number, QUESTION, question.Instruction));
        }
        result.Add(new(result.Count + 1, GOAL, item.Goal));
        foreach (var criterion in brief.Completion.ReplaceLineEndings(LINE).Split(SEPARATOR, MAX_CRITERIA,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            result.Add(new(result.Count + 1, CRITERION, criterion));
        }
        return result.ToImmutable();
    }

    private const int MAX_CRITERIA = 8;
    private const string LINE = "\n";
    private const char SEPARATOR = '\n';
    private const string QUESTION = "Question";
    private const string GOAL = "Goal";
    private const string CRITERION = "Criterion";
}
