using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>One actionable decision or provenance signal in the quality panel.</summary>
/// <param name="Label">Status and scope of the judgment.</param>
/// <param name="Subject">Claim, source name or criterion.</param>
/// <param name="Explanation">Why the judgment was reached.</param>
/// <param name="Reference">Link to the recorded excerpt, if available.</param>
/// <param name="Attention">Whether this row requires inspection.</param>
internal sealed record QualityRow(string Label, string Subject, string Explanation, string? Reference, bool Attention)
{
    internal static IEnumerable<QualityRow> ForTask(WorkItem? item)
    {
        if (item?.Research is null)
        {
            yield break;
        }
        var requirements = ResearchRequirement.From(item);
        var evidence = item.Evidence.Where(entry => entry.Step < item.Steps.Length)
            .SelectMany(entry => entry.Claims).ToArray();
        var report = item.PendingDraft?.Evidence
            ?? item.Evidence.FirstOrDefault(entry => entry.Step == item.Steps.Length);
        var final = item.Critique ?? item.PendingDraft?.Critique;
        foreach (var row in ReviewRows(FINAL, final, report?.Claims.ToArray() ?? [], requirements))
        {
            yield return row;
        }
        foreach (var row in ReviewRows(EVIDENCE, item.Review, evidence, requirements))
        {
            yield return row;
        }
        foreach (string discrepancy in item.Discrepancies)
        {
            yield return new("Compare", discrepancy, "Check the period and scope of each source.", null, true);
        }
        foreach (var rating in item.Confidence)
        {
            yield return new(rating.Level, rating.Claim, rating.Reason, rating.Sources.FirstOrDefault()?.Value,
                rating.Groups == 0);
        }
        var sources = item.Evidence.SelectMany(entry => entry.Sources).ToDictionary(source => source.Id);
        foreach (var source in item.SourceQuality)
        {
            string id = source.Id.Value;
            yield return new(source.Authority, sources[id].Origin,
                $"Freshness · {source.Freshness} · Source group {source.Group.Value}", id, !source.Eligible);
        }
    }

    private static IEnumerable<QualityRow> ReviewRows(string stage, ResearchReview? review,
        IReadOnlyList<WorkClaim> claims, IReadOnlyList<ResearchRequirement> requirements)
    {
        if (review is null)
        {
            yield break;
        }
        yield return new(stage, review.Ready ? "Approved" : "Needs review", review.Explanation, null, !review.Ready);
        foreach (var dispute in review.Disputes)
        {
            foreach (int index in new[] { dispute.Left, dispute.Right })
            {
                var disputed = claims[index - 1];
                yield return new($"{stage} · Conflict {dispute.Left} / {dispute.Right}", disputed.Claim,
                    dispute.Reason, disputed.SourceId, true);
            }
        }
        foreach (var row in review.Coverage)
        {
            var requirement = requirements[row.Number - 1];
            string state = row.Passed ? "Covered" : "Gap";
            yield return new($"{stage} · {requirement.Kind} · {state}", requirement.Text,
                row.Reason, null, !row.Passed);
        }
        foreach (var row in review.Claims)
        {
            var claim = claims[row.Number - 1];
            string state = row.Passed ? "Supported" : "Unsupported";
            yield return new($"{stage} · {state}", claim.Claim, row.Reason, claim.SourceId, !row.Passed);
        }
    }

    internal static string Summary(WorkItem? item)
    {
        if (item?.Research is not { } brief || item.Coverage is not { } coverage)
        {
            return string.Empty;
        }
        var final = item.Critique ?? item.PendingDraft?.Critique;
        var active = final ?? item.Review;
        string scope = final is null ? EVIDENCE : FINAL;
        string claims = active is null || active.Claims.IsEmpty ? "Awaiting item checks"
            : $"{scope} · {active.Claims.Count(check => check.Passed)}/{active.Claims.Length} claims supported";
        int groups = item.SourceQuality.Where(source => source.Eligible).Select(source => source.Group)
            .Distinct().Count();
        int conflicts = (item.Review?.Disputes.Length ?? 0) + (final?.Disputes.Length ?? 0);
        return $"{claims}\n{coverage.Supported.Length}/{item.Questions.Length} questions with evidence · " +
            $"{groups} source groups · {conflicts} review conflicts\n" +
            $"Automatic rewrites · {item.Corrections}/{brief.MaxCorrections}";
    }

    /// <summary>Gets whether the task can open this observation.</summary>
    public bool Linked => Reference is not null;

    private const string FINAL = "Report";
    private const string EVIDENCE = "Evidence";
}
