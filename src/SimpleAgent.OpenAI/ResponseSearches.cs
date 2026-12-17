using System.Text.Json;

namespace SimpleAgent.OpenAI;

/// <summary>Reconciles hosted search confirmations within a single Responses stream.</summary>
internal sealed class ResponseSearches
{
    internal void Completed(JsonElement frame)
    {
        if (Text(frame, JsonFields.ITEM_ID) is { } id)
        {
            _confirmed.TryAdd(id, COMPLETED);
        }
        else
        {
            _unidentifiedCompletion = true;
        }
    }

    internal void ItemDone(JsonElement item)
    {
        if (Text(item, JsonFields.TYPE) != SEARCH)
        {
            return;
        }
        string? status = Text(item, JsonFields.STATUS);
        if (Text(item, JsonFields.ID) is { } id)
        {
            _confirmed[id] = status ?? _confirmed.GetValueOrDefault(id, UNREPORTED);
        }
        else
        {
            _anonymous.Add(status ?? UNREPORTED);
        }
    }

    internal IReadOnlyList<string> Resolve(JsonElement response)
    {
        var statuses = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (response.ValueKind == JsonValueKind.Object
            && response.EnumerateObject().Count(field => field.NameEquals(JsonFields.OUTPUT)) == 1
            && response.GetProperty(JsonFields.OUTPUT) is { ValueKind: JsonValueKind.Array } output)
        {
            foreach (var item in output.EnumerateArray())
            {
                if (Text(item, JsonFields.TYPE) != SEARCH)
                {
                    continue;
                }
                string? status = Text(item, JsonFields.STATUS);
                if (Text(item, JsonFields.ID) is { } id)
                {
                    if (!seen.Add(id))
                    {
                        continue;
                    }
                    status ??= _confirmed.GetValueOrDefault(id);
                }
                statuses.Add(status ?? UNREPORTED);
            }
        }
        // Without IDs we can only prove the larger count seen in either source.
        int unnamedOutput = statuses.Count - seen.Count;
        var missing = _confirmed.Where(pair => !seen.Contains(pair.Key)).Select(pair => pair.Value);
        statuses.AddRange(missing.Skip(unnamedOutput));
        int unmatchedOutput = statuses.Count - _confirmed.Count;
        statuses.AddRange(_anonymous.Skip(unmatchedOutput));
        if (statuses.Count == 0 && _unidentifiedCompletion)
        {
            statuses.Add(COMPLETED);
        }
        return statuses;
    }

    private static string? Text(JsonElement item, string key) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value)
        && value.ValueKind == JsonValueKind.String
        && item.EnumerateObject().Count(field => field.NameEquals(key)) == 1
        && value.GetString() is { } text && (key == JsonFields.STATUS || !string.IsNullOrWhiteSpace(text))
            ? text : null;

    internal bool HasConfirmations => _confirmed.Count > 0 || _anonymous.Count > 0 || _unidentifiedCompletion;
    internal const string SEARCH = "web_search_call";
    private const string COMPLETED = "completed";
    private const string UNREPORTED = "unreported";
    private readonly Dictionary<string, string> _confirmed = new(StringComparer.Ordinal);
    private readonly List<string> _anonymous = [];
    private bool _unidentifiedCompletion;
}
