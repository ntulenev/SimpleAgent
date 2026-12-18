using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Tools;

namespace SealBot;

/// <summary>Limits attempts and successful tool payloads within one indexed question.</summary>
internal sealed class RetrievalBudget
{
    internal RetrievalBudget(int? window)
    {
        Limit = window.HasValue ? Math.Clamp(window.Value / WINDOW_SHARE, 0, MAX_TOKENS) : MAX_TOKENS;
    }

    internal bool Begin()
    {
        if (Attempts >= MAX_ATTEMPTS || Tokens >= Limit)
        {
            return false;
        }
        Attempts++;
        return true;
    }

    internal static string Key(string name, JsonElement input, int version)
    {
        if (input.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }
        var values = input.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal).Select(item =>
        {
            string value = item.Value.ToString().Trim();
            if (name == ToolNames.LIBRARY_SEARCH)
            {
                const char separator = ' ';
                value = string.Join(separator, value.Split(separator, StringSplitOptions.RemoveEmptyEntries))
                    .ToUpperInvariant();
            }
            return new { item.Name, item.Value.ValueKind, value };
        });
        int revision = name == ToolNames.LIBRARY_VERIFY ? version : 0;
        return JsonSerializer.Serialize(new { name, revision, values });
    }

    internal bool Repeated(string key) => _sent.Contains(key);

    internal bool Spend(string key, string output)
    {
        int cost = AgentHost.EstimateTextTokens(output);
        if (cost > Limit - Tokens)
        {
            return false;
        }
        Tokens += cost;
        _sent.Add(key);
        return true;
    }

    internal int Attempts { get; private set; }

    internal int Tokens { get; private set; }

    internal int Limit { get; }

    internal const int MAX_ATTEMPTS = 8;
    private const int WINDOW_SHARE = 3;
    private const int MAX_TOKENS = 6144;
    private readonly HashSet<string> _sent = [];
}
