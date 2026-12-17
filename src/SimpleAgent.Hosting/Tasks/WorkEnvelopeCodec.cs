using System.Text.Json;

namespace SimpleAgent.Hosting;

/// <summary>Separates plain answers from structured step responses and rejects malformed control fields.</summary>
internal static class WorkEnvelopeCodec
{
    internal static WorkEnvelope? Parse(string answer, bool allowTemplate, out bool malformed)
    {
        malformed = false;
        var text = answer.Trim();
        if (text.StartsWith(JSON_START, StringComparison.Ordinal))
        {
            if (!text.EndsWith(JSON_END, StringComparison.Ordinal) || text.Length < JSON_START.Length + JSON_END.Length)
            {
                malformed = true;
                return null;
            }
            text = text[JSON_START.Length..^JSON_END.Length].Trim();
        }
        if (!text.StartsWith(JSON_OBJECT))
        {
            return null;
        }
        try
        {
            var reader = new Utf8JsonReader(System.Text.Encoding.UTF8.GetBytes(text));
            bool template = false;
            bool readerHasControls = false;
            while (reader.Read())
            {
                if (reader is not { CurrentDepth: 1, TokenType: JsonTokenType.PropertyName })
                {
                    continue;
                }
                string name = reader.GetString()!;
                template |= WorkTemplate.IsTemplateField(name);
                if (name.Equals(nameof(WorkEnvelope.Fulfilled), StringComparison.OrdinalIgnoreCase))
                {
                    malformed = true;
                }
                readerHasControls |= _controls.Contains(name);
                malformed |= readerHasControls;
            }
            // Final templates also carry fulfilled and have their own repair path.
            if (allowTemplate && template && !readerHasControls)
            {
                malformed = false;
            }
            var draft = JsonSerializer.Deserialize<WorkEnvelope>(text, _envelopeOptions);
            return draft is not null && !string.IsNullOrWhiteSpace(draft.Answer)
                && draft.Claims is { Length: <= MAX_ENTRIES }
                && draft.Claims.All(c => c is not null && Valid(c.Claim) && Valid(c.Source) && Valid(c.Quote))
                && ValidList(draft.Assumptions) && ValidList(draft.Questions) && ValidList(draft.Conflicts)
                ? draft : null;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool ValidList(string[] values) => values is { Length: <= MAX_ENTRIES } && values.All(Valid);

    private static bool Valid(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= WorkEvidence.MAX_EXCERPT;

    private static readonly HashSet<string> _controls = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(WorkEnvelope.Questions), nameof(WorkEnvelope.Conflicts),
        nameof(WorkEnvelope.StepComplete), nameof(WorkEnvelope.NeedsLookup), nameof(WorkEnvelope.Claims),
        nameof(WorkEnvelope.Assumptions)
    };
    private const char JSON_OBJECT = '{';
    private const string JSON_START = "```json";
    private const string JSON_END = "```";
    private static readonly JsonSerializerOptions _envelopeOptions = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false
    };
    private const int MAX_ENTRIES = 16;
}
