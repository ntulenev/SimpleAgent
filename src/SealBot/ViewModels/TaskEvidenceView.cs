using SimpleAgent.Hosting;

namespace SealBot;

/// <summary>Projects a task snapshot into linked claims, source excerpts and metered requests.</summary>
internal sealed class TaskEvidenceView
{
    internal TaskEvidenceView(WorkItem? item, string? focus, bool showReport)
    {
        _item = item;
        _focus = focus;
        ShowReport = showReport;
    }

    internal bool Contains(string id) => AllSources.Any(entry => entry.Id == id);

    private bool Focused => _focus is not null;
    private bool ShowReport { get; }

    internal string Summary => _item is not { } item ? string.Empty
        : $"{AllSources.Count()} sources · {AllClaims.Count(c => c.SourceId is not null)} linked claims · " +
            $"{item.Repairs} repairs · {item.Replans} replans";
    internal string Checks => _item?.Validate == true ? "Quoted evidence required" : "Standard checks";
    internal string RouteDescription => _item?.Route is { } route
        ? $"Adaptive · {route.Label}{Environment.NewLine}{route.Reason}" : string.Empty;
    internal string Report => _item is { State: WorkState.Completed, Results.Length: > 0 } item
        ? item.FinalResult : "The final report will appear after the task completes.";
    internal string Notes => _item is not { } item ? string.Empty : string.Join("\n\n",
        item.Evidence.SelectMany(e => NotesFor(e, $"Step {e.Step}"))
            .Concat(item.PendingDraft is { } draft ? NotesFor(draft.Evidence, "Draft") : [])
            .Concat(item.Replies.Select(reply => $"Your decision · {reply.Question}\n{reply.Answer}")));

    private static IEnumerable<string> NotesFor(WorkEvidence evidence, string label) =>
        evidence.Conflicts.Select(note => $"{label} · Conflict\n{note}")
            .Concat(evidence.Assumptions.Select(note => $"{label} · Assumption\n{note}"))
            .Concat(evidence.Questions.Select(note => $"{label} · Open question\n{note}"));

    private IEnumerable<WorkSource> AllSources => (_item?.Evidence ?? []).SelectMany(e => e.Sources)
        .Concat(_item?.PendingDraft?.Evidence.Sources ?? []);
    private IEnumerable<WorkClaim> AllClaims => (_item?.Evidence ?? []).SelectMany(e => e.Claims);
    internal IEnumerable<WorkSource> Observations => AllSources.Where(entry => !Focused || entry.Id == _focus);
    internal string EvidenceHint => !AllSources.Any() ? "No recorded observations for this task."
        : Focused ? "Selected source" : "Saved excerpts · Select a claim in Findings to inspect its source.";
    private IEnumerable<WorkClaim> VisibleClaims => ShowReport
        ? (_item?.Evidence.FirstOrDefault(e => _item.State == WorkState.Completed
            && e.Step == _item.Results.Length)?.Claims ?? [])
        : AllClaims;
    internal string ClaimsLabel => VisibleClaims.Any() ? "Claims and sources" : "No recorded claims.";
    internal IEnumerable<object> Claims => VisibleClaims.Select(claim => new
    {
        claim.Claim,
        claim.Quote,
        claim.SourceId,
        Link = claim.SourceId is null ? "Unmatched" : $"View {claim.SourceId}  →",
        Linked = claim.SourceId is not null
    });

    internal string Budget => _item is null ? string.Empty
        : $"Limits · {_item.Limits.MaxRequests} requests · {_item.Limits.MaxTools} tools · " +
            $"{_item.Limits.MaxTokens:N0} tokens · {_item.Limits.MaxMinutes} min";
    internal string Coverage => _item is null || _item.Requests == _item.Timeline.Length ? string.Empty
        : "Some older requests have no recorded measurements.";
    internal IEnumerable<object> Measurements => (_item?.Timeline ?? []).Select(entry => new
    {
        Sequence = $"#{entry.Number}",
        Phase = entry.Reviewing ? "Review" : entry.Planning ? "Plan" : $"Step {entry.Step}",
        Time = entry.Duration is { } duration ? $"{duration.TotalSeconds:N2}s" : "Unfinished",
        Tokens = entry.Total is { } count ? $"{count:N0} tokens" : "Unknown",
        Breakdown = $"In {entry.Input?.ToString() ?? "?"} · Out {entry.Output?.ToString() ?? "?"}",
        Tools = $"{Count(entry.Tools, "tool")} · {Count(entry.ToolErrors, "error")}",
        Price = Cost(entry.EstimatedUsd)
    });

    internal static string Count(int value, string label) => value == 1 ? $"1 {label}" : $"{value} {label}s";

    internal static string Cost(decimal? value) => value.HasValue ? $"~${value.Value:F5}" : "Cost unknown";

    private readonly string? _focus;
    private readonly WorkItem? _item;
}
