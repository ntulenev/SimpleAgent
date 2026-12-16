using Microsoft.Extensions.Options;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Hosting;

/// <summary>Atomically replaces a versioned per-user checkpoint without saving messages or tool permissions.</summary>
internal sealed class ConversationStore : IConversationStore
{
    /// <summary>Resolves the optional checkpoint location from validated host settings.</summary>
    /// <param name="options">Session name and profile directory.</param>
    public ConversationStore(IOptions<SessionOptions> options) : this(options, false) { }

    internal ConversationStore(IOptions<SessionOptions> options, bool codex)
    {
        ArgumentNullException.ThrowIfNull(options);
        var settings = options.Value;
        if (!settings.IsValid || !Path.IsPathFullyQualified(settings.DirectoryPath))
        {
            throw new ArgumentException("Invalid conversation storage settings.", nameof(options));
        }
        if (settings.SessionName is { } name)
        {
            _path = Path.Combine(settings.DirectoryPath, codex ? $"codex-{name}.txt" : $"v1-{name}.txt");
        }
    }

    /// <inheritdoc/>
    public ResponseId? Load()
    {
        if (_path is null)
        {
            return null;
        }
        try
        {
            using var reader = File.OpenText(_path);
            var buffer = new char[MAX_ID_LENGTH + 1];
            string id = new(buffer, 0, reader.ReadBlock(buffer, 0, buffer.Length));
            Validate(id);
            return new ResponseId(id);
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public void Save(ResponseId response)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (_path is null)
        {
            return;
        }

        Validate(response.Value);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        string temporary = _path + "." + Path.GetRandomFileName();
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(response.Value);
            }
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <inheritdoc/>
    public void Reset()
    {
        if (_path is not null)
        {
            try
            {
                File.Delete(_path);
            }
            catch (DirectoryNotFoundException)
            {
                // This profile has never saved a conversation.
            }
        }
    }

    private static void Validate(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MAX_ID_LENGTH || value.Any(char.IsControl))
        {
            throw new InvalidDataException("Invalid session checkpoint. Reset it or use a different session name.");
        }
    }

    private const int MAX_ID_LENGTH = 512;
    private readonly string? _path;
}
