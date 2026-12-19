using System.Collections.Immutable;

namespace SimpleAgent.Hosting;

/// <summary>Local evidence coverage of the current investigation, independent of model confidence.</summary>
/// <param name="Supported">Questions with at least one matched claim and no declared lookup gap.</param>
/// <param name="Pending">Unattempted questions and steps still awaiting ordered acceptance.</param>
/// <param name="Gaps">Incomplete or rejected questions requiring another look.</param>
/// <param name="Discrepancies">Potential conflicts that the report must address.</param>
/// <param name="Assumptions">Assumptions made while collecting evidence.</param>
/// <param name="OpenQuestions">Decisions awaiting human input.</param>
public sealed record ResearchCoverage(ImmutableArray<int> Supported, ImmutableArray<int> Pending,
    ImmutableArray<int> Gaps, ImmutableArray<string> Discrepancies, ImmutableArray<string> Assumptions,
    ImmutableArray<string> OpenQuestions)
{
    internal static ResearchCoverage? Analyze(WorkItem item)
    {
        if (item.Research is null)
        {
            return null;
        }
        var matched = item.Findings.Where(finding => finding.Quote is not null)
            .SelectMany(finding => finding.Steps).ToHashSet();
        var judgments = item.Review?.Claims ?? [];
        var disputes = item.Review?.Disputes ?? [];
        var disputed = disputes.SelectMany(pair => new[] { pair.Left, pair.Right }).ToHashSet();
        var steps = item.Evidence.SelectMany(entry => entry.Claims.Select(_ => entry.Step)).ToArray();
        foreach (var row in judgments)
        {
            if ((!row.Passed || disputed.Contains(row.Number)) && row.Number > 0 && row.Number <= steps.Length)
            {
                matched.Remove(steps[row.Number - 1]);
            }
        }
        var supported = ImmutableArray.CreateBuilder<int>();
        var pending = ImmutableArray.CreateBuilder<int>();
        var gaps = ImmutableArray.CreateBuilder<int>();
        var draft = item.PendingDraft?.Evidence;
        foreach (var question in item.Questions)
        {
            int number = question.Number;
            var evidence = item.Evidence.FirstOrDefault(entry => entry.Step == number);
            if (number > item.Results.Length && number != draft?.Step)
            {
                pending.Add(number);
            }
            else if (matched.Contains(number) && evidence is { Fulfilled: true, NeedsLookup: false }
                && evidence.Questions.IsEmpty && evidence.Conflicts.IsEmpty
                && item.Review?.Coverage.Any(row => row.Number == number && !row.Passed) != true)
            {
                supported.Add(number);
            }
            else
            {
                gaps.Add(number);
            }
        }
        return new(supported.ToImmutable(), pending.ToImmutable(), gaps.ToImmutable(),
            [.. item.Discrepancies.Concat(draft?.Conflicts ?? []).Concat(disputes.Select(pair => pair.Reason))
                .Distinct()],
            [.. item.Evidence.SelectMany(entry => entry.Assumptions).Distinct()], draft?.Questions ?? []);
    }
}
