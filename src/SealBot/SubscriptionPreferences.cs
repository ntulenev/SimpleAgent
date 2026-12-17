using System.IO;

namespace SealBot;

/// <summary>Owns the desktop settings directory and publishes complete preference files.</summary>
internal sealed class SubscriptionPreferences : ISubscriptionPreferences
{
    private SubscriptionPreferences(string folder)
    {
        _modelPath = Path.Combine(folder, "models.json");
        _providerPath = Path.Combine(folder, "provider.txt");
        _models = ModelPreferences.Load(_modelPath);
    }

    internal static ISubscriptionPreferences Local(string? folder) => new SubscriptionPreferences(folder ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SealBot"));

    /// <inheritdoc/>
    public bool ModelReadFailed => _models.ReadFailed;

    /// <inheritdoc/>
    public string? Selected => _models.Selected;

    /// <inheritdoc/>
    public bool? ReadApiMode()
    {
        try
        {
            return File.ReadAllText(_providerPath).Trim() switch
            {
                API_MODE => true,
                CHATGPT_MODE => false,
                _ => throw new IOException("Invalid provider preference. Select the provider again.")
            };
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public void SaveApiMode(bool api) => Publish(_providerPath, api ? API_MODE : CHATGPT_MODE);

    /// <inheritdoc/>
    public string? Resolve(string id, IReadOnlyList<string> supported, string? standard)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(supported);
        return _models.Resolve(id, supported, standard);
    }

    /// <inheritdoc/>
    public void SaveModel(string id, string? level)
    {
        ArgumentNullException.ThrowIfNull(id);
        _models.Save(_modelPath, id, level);
    }

    internal static void Publish(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Path.GetRandomFileName();
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(content);
            }
            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private const string API_MODE = "api";
    private const string CHATGPT_MODE = "chatgpt";
    private readonly string _modelPath;
    private readonly string _providerPath;
    private readonly ModelPreferences _models;
}
