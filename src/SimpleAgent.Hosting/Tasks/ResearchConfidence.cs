using System.Collections.Immutable;
using SimpleAgent.Models.Tasks;

namespace SimpleAgent.Hosting;

/// <summary>Explainable evidence strength for one conclusion, without a probability estimate.</summary>
/// <param name="Claim">Verbatim statement in a checked step.</param>
/// <param name="Sources">Distinct observations cited for the statement.</param>
/// <param name="Groups">Eligible provenance groups backing this statement.</param>
/// <param name="Level">Strength label derived from evidence and reviewer judgments.</param>
/// <param name="Reason">The limiting factor or basis for this level.</param>
public sealed record ResearchConfidence(string Claim, ImmutableArray<SourceId> Sources, int Groups,
    string Level, string Reason)
{
    internal static ImmutableArray<ResearchConfidence> Assess(WorkItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Research is null)
        {
            return [];
        }
        var quality = item.SourceQuality.ToDictionary(source => source.Id);
        var observations = item.Evidence.SelectMany(entry => entry.Sources).ToDictionary(source => source.Key);
        var claims = item.Evidence.SelectMany(entry => entry.Claims).ToArray();
        var rows = (item.Review?.Claims ?? ImmutableArray<ResearchJudgment>.Empty)
            .AddRange(item.Critique?.Claims ?? ImmutableArray<ResearchJudgment>.Empty);
        var disputed = item.Review?.Disputes.SelectMany(pair => new[] { pair.Left, pair.Right }).ToHashSet() ?? [];
        var result = ImmutableArray.CreateBuilder<ResearchConfidence>();
        foreach (var group in claims.Index().GroupBy(pair => pair.Item.Claim.Trim(), StringComparer.Ordinal))
        {
            var ids = new HashSet<SourceId>();
            var origins = new HashSet<SourceId>();
            string? failure = null;
            bool pending = false;
            foreach (var (index, claim) in group)
            {
                if (claim.SourceKey is not { } key || !observations.TryGetValue(key, out var source)
                    || !source.SupportsQuote(claim.Quote))
                {
                    failure = "Missing verified quotation";
                    continue;
                }
                ids.Add(key);
                if (index >= rows.Length)
                {
                    pending = true;
                    continue;
                }
                if (!rows[index].Passed || disputed.Contains(index + 1))
                {
                    failure = rows[index].Passed ? "Unresolved contradiction" : rows[index].Reason;
                    continue;
                }
                if (quality[key].Eligible)
                {
                    origins.Add(quality[key].Group);
                }
            }
            var (level, reason) = failure is not null ? ("Contested", failure)
                : origins.Count > 1 ? ("Corroborated", "Reviewed evidence from distinct source groups")
                : origins.Count == 1 ? ("Single source", "One reviewed source group")
                : pending ? ("Pending", "Awaiting semantic verification")
                : ("Limited", "Only stale or indirect support");
            result.Add(new(group.Key, [.. ids.OrderBy(id => id.Value, StringComparer.Ordinal)],
                origins.Count, level, reason));
        }
        return result.ToImmutable();
    }
}
