using System.Text.Json;

namespace SimpleAgent.Hosting;

/// <summary>Separates plain answers from structured step responses and rejects malformed control fields.</summary>
internal static class WorkEnvelopeCodec
{
    internal static WorkEnvelope? Parse(string answer, out bool malformed)
    {
        malformed = false;
        var text = answer.Trim();
        if (text.StartsWith(JSON_START, StringComparison.Ordinal) && text.EndsWith(JSON_END, StringComparison.Ordinal))
        {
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
            bool completion = false;
            while (reader.Read())
            {
                if (reader is not { CurrentDepth: 1, TokenType: JsonTokenType.PropertyName })
                {
                    continue;
                }
                string name = reader.GetString()!;
                template |= WorkTemplate.IsTemplateField(name);
                completion |= name.Equals(nameof(WorkEnvelope.Fulfilled), StringComparison.OrdinalIgnoreCase);
                malformed |= _controls.Contains(name);
            }
            // Final templates also carry fulfilled and have their own repair path.
            malformed |= completion && !template;
            var draft = JsonSerializer.Deserialize<WorkEnvelope>(text, _envelopeOptions);
            return draft is not null && !string.IsNullOrWhiteSpace(draft.Answer)
                && draft.Claims is { Length: <= MAX_ENTRIES }
                && draft.Claims.All(c => c is not null && Valid(c.Claim) && Valid(c.Source) && Valid(c.Quote))
                && ValidList(draft.Assumptions) && ValidList(draft.Questions) && ValidList(draft.Conflicts)
                ? draft : null;
        }
        catch (JsonException)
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
