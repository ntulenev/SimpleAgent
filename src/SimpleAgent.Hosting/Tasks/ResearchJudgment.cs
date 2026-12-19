using System.Collections.Immutable;
using System.Text.Json;

namespace SimpleAgent.Hosting;

/// <summary>A reviewer decision tied by ordinal to an immutable list supplied by the host.</summary>
/// <param name="Number">One-based index of the evaluated item.</param>
/// <param name="Passed">Whether the evidence supports this item.</param>
/// <param name="Reason">Short explanation of the decision.</param>
public sealed record ResearchJudgment(int Number, bool Passed, string Reason)
{
    internal static ImmutableArray<ResearchJudgment> Read(JsonElement list, int expected)
    {
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() != expected)
        {
            throw new JsonException("Incomplete review.");
        }
        var result = ImmutableArray.CreateBuilder<ResearchJudgment>(expected);
        foreach (var row in list.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object || row.EnumerateObject().Count() != FIELDS
                || !row.TryGetProperty(NUMBER, out var index) || index.ValueKind != JsonValueKind.Number
                || !index.TryGetInt32(out int number) || number != result.Count + 1
                || !row.TryGetProperty(PASSED, out var passed)
                || passed.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                || !row.TryGetProperty(REASON, out var text) || text.ValueKind != JsonValueKind.String
                || text.GetString() is not { Length: <= MAX_REASON } reason || string.IsNullOrWhiteSpace(reason))
            {
                throw new JsonException("Invalid item assessment.");
            }
            result.Add(new(number, passed.GetBoolean(), reason.Trim()));
        }
        return result.MoveToImmutable();
    }

    internal static object Schema => new
    {
        type = "array",
        items = new
        {
            type = "object",
            additionalProperties = false,
            required = new[] { NUMBER, PASSED, REASON },
            properties = new
            {
                number = new { type = "integer" },
                passed = new { type = "boolean" },
                reason = new { type = "string" }
            }
        }
    };

    internal const int MAX_REASON = 400;
    private const int FIELDS = 3;
    private const string NUMBER = "number";
    private const string PASSED = "passed";
    private const string REASON = "reason";
}
