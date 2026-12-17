using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.OpenAI;

/// <summary>Reads and formats the optional usage fields in completed or partial responses.</summary>
internal static class ResponseUsage
{
    internal static void Attach(Exception error, JsonElement response)
    {
        var counts = Read(response);
        int searches = 0;
        int errors = 0;
        if (response.ValueKind == JsonValueKind.Object
            && response.EnumerateObject().Count(field => field.NameEquals(JsonFields.OUTPUT)) == 1
            && response.GetProperty(JsonFields.OUTPUT) is { ValueKind: JsonValueKind.Array } output)
        {
            foreach (var item in output.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || item.EnumerateObject().Count(field => field.NameEquals(JsonFields.TYPE)) != 1
                    || item.GetProperty(JsonFields.TYPE) is not { ValueKind: JsonValueKind.String } type
                    || !type.ValueEquals("web_search_call"))
                {
                    continue;
                }
                searches++;
                if (item.TryGetProperty(JsonFields.STATUS, out var status) && status.ValueKind == JsonValueKind.String
                    && status.GetString() is "failed" or "incomplete")
                {
                    errors++;
                }
            }
        }
        FailedUsage.Attach(error, counts.Total, counts.Input, counts.Output, searches, errors);
    }

    internal static TokenUsage Read(JsonElement response)
    {
        JsonElement usage = default;
        if (response.ValueKind == JsonValueKind.Object)
        {
            response.TryGetProperty(JsonFields.USAGE, out usage);
            if (response.EnumerateObject().Count(entry => entry.NameEquals(JsonFields.USAGE)) > 1
                || usage.ValueKind == JsonValueKind.Object
                    && usage.EnumerateObject().GroupBy(entry => entry.Name).Any(group => group.Count() > 1))
            {
                return new TokenUsage(null, null, INVALID);
            }
        }
        long? Count(string key)
        {
            if (usage.ValueKind != JsonValueKind.Object || !usage.TryGetProperty(key, out var value)
                || value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }
            return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long count) ? count : INVALID;
        }

        return new TokenUsage(Count(JsonFields.INPUT_TOKENS), Count(JsonFields.OUTPUT_TOKENS),
            Count(JsonFields.TOTAL_TOKENS));
    }

    internal static string DescribeUsage(JsonElement response)
    {
        if (response.ValueKind != JsonValueKind.Object || !response.TryGetProperty(JsonFields.USAGE, out var usage) ||
            usage.ValueKind != JsonValueKind.Object)
        {
            return "Usage unreported by provider.";
        }

        static string Count(JsonElement source, string field) =>
            source.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt64(out long count) ? count.ToString("N0") : "unreported";

        string text = $"Input: {Count(usage, JsonFields.INPUT_TOKENS)} · " +
            $"Output: {Count(usage, JsonFields.OUTPUT_TOKENS)} · " +
            $"Total: {Count(usage, JsonFields.TOTAL_TOKENS)}";
        if (usage.TryGetProperty(JsonFields.INPUT_TOKENS_DETAILS, out var input)
            && input.ValueKind == JsonValueKind.Object)
        {
            text += $"\nCached input: {Count(input, JsonFields.CACHED_TOKENS)}";
        }
        if (usage.TryGetProperty(JsonFields.OUTPUT_TOKENS_DETAILS, out var output)
            && output.ValueKind == JsonValueKind.Object)
        {
            text += $"\nReasoning tokens in output: {Count(output, JsonFields.REASONING_TOKENS)}";
        }
        return text;
    }

    private const long INVALID = -1;
}
