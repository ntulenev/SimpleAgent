using System.Collections.Immutable;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SimpleAgent.Hosting;

/// <summary>A reviewer-reported contradiction between two numbered claims in the same assessment.</summary>
/// <param name="Left">Earlier claim number.</param>
/// <param name="Right">Later claim number.</param>
/// <param name="Reason">Explanation of the incompatible interpretations.</param>
public sealed record ResearchDispute(int Left, int Right, string Reason)
{
    internal static ImmutableArray<ResearchDispute> Read(JsonElement list, int count)
    {
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > LIMIT)
        {
            throw new JsonException("Invalid dispute list.");
        }
        var result = ImmutableArray.CreateBuilder<ResearchDispute>();
        var seen = new HashSet<(int, int)>();
        foreach (var row in list.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || row.EnumerateObject().Count() != FIELDS
                || !row.TryGetProperty(LEFT, out var first) || first.ValueKind != JsonValueKind.Number
                || !first.TryGetInt32(out int left) || left <= 0
                || !row.TryGetProperty(RIGHT, out var last) || last.ValueKind != JsonValueKind.Number
                || !last.TryGetInt32(out int right) || right <= left || right > count || !seen.Add((left, right))
                || !row.TryGetProperty(REASON, out var text) || text.ValueKind != JsonValueKind.String
                || text.GetString() is not { Length: <= ResearchJudgment.MAX_REASON } reason
                || string.IsNullOrWhiteSpace(reason))
            {
                throw new JsonException("Invalid dispute.");
            }
            result.Add(new(left, right, reason.Trim()));
        }
        return result.ToImmutable();
    }

    internal static IEnumerable<string> Opposing(IEnumerable<ResearchFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        var statements = new Dictionary<string, (bool Negative, string Source)>(StringComparer.OrdinalIgnoreCase);
        foreach (var finding in findings)
        {
            if (finding.Quote is not { } quote)
            {
                continue;
            }
            var matches = _negative.Matches(quote);
            if (matches.Count > 1)
            {
                continue;
            }
            string subject = _spaces.Replace(_negative.Replace(quote, string.Empty), SPACE).Trim().TrimEnd(DOT);
            if (string.IsNullOrWhiteSpace(subject))
            {
                continue;
            }
            bool negative = matches.Count == 1;
            if (statements.TryGetValue(subject, out var other) && other.Negative != negative)
            {
                yield return $"Check opposite statements in {other.Source} and {finding.Source.Id}";
            }
            statements.TryAdd(subject, (negative, finding.Source.Id));
        }
    }

    internal static object Schema => new
    {
        type = "array",
        items = new
        {
            type = "object",
            additionalProperties = false,
            required = new[] { LEFT, RIGHT, REASON },
            properties = new
            {
                left = new { type = "integer" },
                right = new { type = "integer" },
                reason = new { type = "string" }
            }
        }
    };

    private const int LIMIT = 16;
    private const int FIELDS = 3;
    private const string LEFT = "left";
    private const string RIGHT = "right";
    private const string REASON = "reason";
    private const string SPACE = " ";
    private const char DOT = '.';
    private static readonly Regex _negative = new(@"\b(?:not|never|не)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex _spaces = new(@"\s+", RegexOptions.NonBacktracking);
}
