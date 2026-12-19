using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using SimpleAgent.Models.Tasks;
using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>Observable provenance signals for one source, without inferred publisher credentials.</summary>
/// <param name="Id">Stable task reference.</param>
/// <param name="Authority">What this kind of observation can establish.</param>
/// <param name="Freshness">Explicit date evidence evaluated against the task checkpoint.</param>
/// <param name="Group">Representative source with related origin or matching content.</param>
/// <param name="Eligible">Whether the observation can supply direct support.</param>
public sealed record ResearchSourceQuality(SourceId Id, string Authority, string Freshness,
    SourceId Group, bool Eligible)
{
    internal static ImmutableArray<ResearchSourceQuality> Assess(IEnumerable<WorkSource> observations,
        DateTimeOffset checkpoint)
    {
        ArgumentNullException.ThrowIfNull(observations);
        var origins = new Dictionary<string, SourceId>(StringComparer.OrdinalIgnoreCase);
        var copies = new Dictionary<string, SourceId>(StringComparer.Ordinal);
        var results = ImmutableArray.CreateBuilder<ResearchSourceQuality>();
        var date = DateOnly.FromDateTime(checkpoint.UtcDateTime);
        foreach (var source in observations)
        {
            string origin = Origin(source);
            bool lead = source.Tool == ToolNames.WEB;
            string authority = lead ? "Search lead" : source.Tool == ToolNames.CALCULATOR ? "Computed result"
                : source.Document ? "Selected document" : origin.StartsWith(WEB_PREFIX, StringComparison.Ordinal)
                    ? "Retrieved page" : "Tool observation";
            string text = _whitespace.Replace(source.Excerpt.Trim(), SPACE);
            var group = source.Key;
            if (!lead && text.Length > 0)
            {
                var existing = origins.GetValueOrDefault(origin);
                var duplicate = copies.GetValueOrDefault(text);
                group = existing ?? duplicate ?? source.Key;
                if (existing is not null && duplicate is not null && existing != duplicate)
                {
                    Merge(origins, copies, results, existing, duplicate);
                }
                origins[origin] = group;
                copies[text] = group;
            }
            string freshness = lead ? UNKNOWN : FreshnessOf(text, date);
            results.Add(new(source.Key, authority, freshness, group, !lead && text.Length > 0 && freshness != EXPIRED));
        }
        return results.ToImmutable();
    }

    private static void Merge(Dictionary<string, SourceId> origins, Dictionary<string, SourceId> copies,
        ImmutableArray<ResearchSourceQuality>.Builder results, SourceId keep, SourceId remove)
    {
        foreach (var map in new[] { origins, copies })
        {
            foreach (string key in map.Keys.Where(key => map[key] == remove).ToArray())
            {
                map[key] = keep;
            }
        }
        for (int index = 0; index < results.Count; index++)
        {
            if (results[index].Group == remove)
            {
                results[index] = results[index] with { Group = keep };
            }
        }
    }

    private static string Origin(WorkSource source)
    {
        if (Uri.TryCreate(source.Origin, UriKind.Absolute, out var url)
            && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp))
        {
            return WEB_PREFIX + url.Host.TrimEnd(DOT);
        }
        return source.Document ? source.Origin.Trim() : source.Tool;
    }

    private static string FreshnessOf(string text, DateOnly date)
    {
        var match = _expires.Match(text);
        if (match.Success && DateOnly.TryParseExact(match.Groups[1].Value, ISO, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var expiry))
        {
            return expiry < date ? EXPIRED : $"Valid through {expiry.ToString(ISO, CultureInfo.InvariantCulture)}";
        }
        return UNKNOWN;
    }

    private const char DOT = '.';
    private const string SPACE = " ";
    private const string WEB_PREFIX = "host:";
    private const string EXPIRED = "Expired";
    private const string UNKNOWN = "Unknown";
    private const string ISO = "yyyy-MM-dd";
    private static readonly Regex _expires = new(@"\b(?:expires|valid through|valid until)\s*:?\s*(\d{4}-\d\d-\d\d)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex _whitespace = new(@"\s+", RegexOptions.NonBacktracking);
}
