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
            return saved?.Levels is null ? new() : saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    internal void Save(string path, string id, string? level)
    {
        Selected = id;
        if (level is not null)
        {
            Levels[id] = level;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N");
        File.WriteAllText(temporary, JsonSerializer.Serialize(this));
        File.Move(temporary, path, true);
    }

    internal string? Resolve(string id, string[] supported, string? standard)
    {
        if (Levels.TryGetValue(id, out var saved) && supported.Contains(saved))
        {
            return saved;
        }

        return standard is not null && supported.Contains(standard) ? standard : null;
    }

    public string? Selected { get; set; }
    public Dictionary<string, string> Levels { get; set; } = [];
}
