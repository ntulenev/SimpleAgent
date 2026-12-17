using System.Text.Json;
using System.Text.Json.Serialization;
using SimpleAgent.Models.Runs;

namespace SealBot.Answers;

/// <summary>Accepts a small set of typed data blocks. Unknown or invalid blocks stay readable as code.</summary>
internal static class WidgetParser
{
    internal static (string Tag, IWidgetData Data)? Parse(string? kind, string content,
        DesktopTopic topic = DesktopTopic.Default)
    {
        if (content.Length > WidgetTextLimits.BLOCK)
        {
            return null;
        }

        try
        {
            string? tag = kind?.Trim().ToLowerInvariant();
            if (topic != DesktopTopic.Default && tag is null or "" or "json")
            {
                tag = topic.WidgetTag();
            }
            if (tag == "sports")
            {
                tag = SportsTag(content);
            }
            return tag is not null && _contracts.TryGetValue(tag, out var parse) && parse(content) is { } data
                ? (tag, data) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static bool IsWidget(string? kind, DesktopTopic topic)
    {
        string? tag = kind?.Trim().ToLowerInvariant();
        return tag is not null && _contracts.ContainsKey(tag)
            || topic != DesktopTopic.Default && tag is null or "" or "json";
    }

    private static string SportsTag(string content)
    {
        using var document = JsonDocument.Parse(content);
        return document.RootElement.ValueKind == JsonValueKind.Object &&
            document.RootElement.TryGetProperty(EVENTS_KEY, out _) ? "timeline" : "sports";
    }

    internal static bool IsLabel(string? text) => IsSingleLine(text, WidgetTextLimits.LABEL);

    internal static bool IsSingleLine(string? text, int limit) => !string.IsNullOrWhiteSpace(text) &&
        text.Length <= limit && !text.Any(char.IsControl);

    private static T? Read<T>(string content) => JsonSerializer.Deserialize<T>(content, _json);

    private static readonly Dictionary<string, Func<string, IWidgetData?>> _contracts = new(StringComparer.Ordinal)
    {
        ["weather"] = text => Read<Weather>(text) is { IsValid: true } data ? data : null,
        ["sports"] = text => Read<SportsBrief>(text) is { IsValid: true } data ? data : null,
        ["games"] = text => Read<GameGuide>(text) is { IsValid: true } data ? data : null,
        ["news"] = text => Read<NewsDigest>(text) is { IsValid: true } data ? data : null,
        ["newyear"] = text => Read<HolidayGreeting>(text) is { IsValid: true } data ? data : null,
        ["christmas"] = text => Read<HolidayGreeting>(text) is { IsValid: true } data ? data : null,
        ["list"] = text => Read<ReferenceList>(text) is { IsValid: true } data ? data : null,
        ["address"] = text => Read<PlaceDirectory>(text) is { IsValid: true } data ? data : null,
        ["hours"] = text => Read<OpeningHours>(text) is { IsValid: true } data ? data : null,
        ["recipe"] = text => Read<Recipe>(text) is { IsValid: true } data ? data : null,
        ["steps"] = text => Read<Procedure>(text) is { IsValid: true } data ? data : null,
        ["result"] = text => Read<Calculation>(text) is { IsValid: true } data ? data : null,
        ["bars"] = text => Read<Comparison>(text) is { IsValid: true } data ? data : null,
        ["unsolved"] = text => Read<Unsolved>(text) is { IsValid: true } data ? data : null,
        ["timeline"] = text => Read<Timeline>(text) is { IsValid: true } data ? data : null,
        ["checklist"] = text => Read<Checklist>(text) is { IsValid: true } data ? data : null,
        ["clocks"] = text => Read<Clocks>(text) is { IsValid: true } data ? data : null,
        ["trend"] = text => Read<Trend>(text) is { IsValid: true } data ? data : null,
        ["tradeoffs"] = text => Read<Tradeoffs>(text) is { IsValid: true } data ? data : null
    };
    private static readonly JsonSerializerOptions _json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = 5,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private const string EVENTS_KEY = "events";
}
