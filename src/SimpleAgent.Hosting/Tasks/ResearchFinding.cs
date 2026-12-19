using System.Collections.Immutable;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>A distinct attributed finding or a provider link awaiting content verification.</summary>
/// <param name="Steps">Questions contributing the same claim and observation.</param>
/// <param name="Source">Original tool output or provider reference.</param>
/// <param name="Claim">Locally matched claim, absent for link-only references.</param>
/// <param name="Quote">Literal supporting text, absent for link-only references.</param>
public sealed record ResearchFinding(ImmutableArray<int> Steps, WorkSource Source, string? Claim, string? Quote)
{
    internal static ImmutableArray<ResearchFinding> Collect(WorkItem item)
    {
        if (item.Research is null)
        {
            return [];
        }
        var entries = item.Evidence.Where(entry => entry.Step < item.Steps.Length).ToArray();
        var sources = entries.SelectMany(entry => entry.Sources).ToDictionary(source => source.Key);
        var matches = from entry in entries
                      from claim in entry.Claims
                      where claim.SourceKey is not null
                      let source = sources.GetValueOrDefault(claim.SourceKey!)
                      where source is not null && source.Tool != ToolNames.WEB && source.SupportsQuote(claim.Quote)
                      group entry.Step by (source, claim.Claim, claim.Quote) into found
                      select new ResearchFinding([.. found.Distinct()], found.Key.source,
                          found.Key.Claim, found.Key.Quote);
        var links = from entry in entries
                    from source in entry.Sources
                    where source.Tool == ToolNames.WEB
                    select new ResearchFinding([entry.Step], source, null, null);
        return [.. matches.Concat(links)];
    }

    internal static ImmutableArray<string> Conflicts(WorkItem item)
    {
        var reported = item.Evidence.SelectMany(entry => entry.Conflicts);
        var differences = from finding in item.Findings
                          where finding.Quote?.Contains(SEPARATOR) == true
                          let parts = finding.Quote!.Split(SEPARATOR, PARTS, StringSplitOptions.TrimEntries)
                          where parts[0].Length > 0 && parts[1].Length > 0
                          group (Value: parts[1], finding.Source.Id) by parts[0].ToUpperInvariant() into field
                          where field.Select(pair => pair.Value)
                              .Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any()
                          let ids = string.Join(", ", field.Select(x => x.Id).Distinct())
                          select $"Check differing values for {field.Key} in {ids}";
        var opposite = ResearchDispute.Opposing(item.Findings);
        return [.. reported.Concat(differences).Concat(opposite).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private const char SEPARATOR = ':';
    private const int PARTS = 2;
}
