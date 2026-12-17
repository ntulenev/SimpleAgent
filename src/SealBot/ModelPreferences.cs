using System.IO;
using System.Text.Json;

namespace SealBot;

/// <summary>Stores the selected model and reasoning effort per model for this Windows user.</summary>
internal sealed class ModelPreferences
{
    internal static ModelPreferences Load(string path)
    {
        try
        {
            var saved = JsonSerializer.Deserialize<ModelPreferences>(File.ReadAllText(path));
            return saved?.Levels is null ? new() { ReadFailed = true } : saved;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new() { ReadFailed = true };
        }
    }

    internal void Save(string path, string id, string? level)
    {
        var next = new ModelPreferences { Selected = id, Levels = new(Levels) };
        if (level is not null)
        {
            next.Levels[id] = level;
        }
        SubscriptionPreferences.Publish(path, JsonSerializer.Serialize(next));
        ReadFailed = false;
        Selected = next.Selected;
        Levels = next.Levels;
    }

    internal string? Resolve(string id, IReadOnlyList<string> supported, string? standard)
    {
        if (Levels.TryGetValue(id, out var saved) && supported.Contains(saved))
        {
            return saved;
        }

        return standard is not null && supported.Contains(standard) ? standard : null;
    }

    internal bool ReadFailed { get; private set; }
    public string? Selected { get; set; }
    public Dictionary<string, string> Levels { get; set; } = [];
}
