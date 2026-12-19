using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Shows the reviewed brief, coverage, dependencies and independent review in the task desk.</summary>
internal static class ResearchOverview
{
    internal static string Describe(WorkItem? item)
    {
        if (item?.Research is not { } brief || item.Coverage is not { } coverage)
        {
            return string.Empty;
        }
        string limit = brief.MaxUsd is { } usd ? $" · Model budget USD {usd}" : string.Empty;
        var lines = new List<string>
        {
            $"Evidence · {coverage.Supported.Length}/{item.Questions.Length} supported · " +
                $"{coverage.Pending.Length} pending · {coverage.Gaps.Length} gaps",
            $"Replans · {item.Replans} used · Automatic limit {brief.MaxReplans}{limit}",
            $"Scope · {brief.Constraints}",
            $"Completion · {brief.Completion}",
            $"Deliverable · {brief.Deliverable}"
        };
        if (brief.Project is not null)
        {
            lines.Add($"Project · {brief.Project}");
        }
        foreach (var question in item.Questions)
        {
            string status = coverage.Supported.Contains(question.Number) ? "Supported"
                : coverage.Gaps.Contains(question.Number) ? "Gap" : "Pending";
            string depends = question.DependsOn.IsEmpty ? string.Empty
                : $" · After {string.Join(", ", question.DependsOn)}";
            lines.Add($"{question.Number}. {question.Instruction} · {status}{depends}");
        }
        lines.AddRange(coverage.Discrepancies.Select(note => $"Compare · {note}"));
        lines.AddRange(coverage.OpenQuestions.Select(note => $"Decision · {note}"));
        if (item.Review is { } review)
        {
            string status = review.Ready ? "Ready" : "Action needed";
            lines.Add($"Evidence review · {status} · {review.Explanation}");
        }
        return string.Join(Environment.NewLine, lines);
    }
}
