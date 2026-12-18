namespace SimpleAgent.Hosting;

/// <summary>A transient user statement awaiting review in its original profile.</summary>
/// <param name="Profile">Profile selected during the turn.</param>
/// <param name="Kind">Proposed category.</param>
/// <param name="Text">Original statement from the user.</param>
/// <param name="Chat">Optional local history identifier.</param>
/// <param name="Exchange">Position in the conversation, starting at one.</param>
public sealed record MemorySuggestion(string Profile, string Kind, string Text, Guid? Chat, int Exchange)
{
    /// <summary>Gets a local reference without retaining another copy of the message.</summary>
    public string Source => Chat is { } id
        ? $"SealBot · chat {id:D} · exchange {Exchange}"
        : $"SealBot · unsaved chat · exchange {Exchange}";

    /// <summary>Detects short first-person statements without sending data to a service.</summary>
    /// <param name="profile">Active profile.</param>
    /// <param name="message">User input before prompt assembly.</param>
    /// <param name="chat">Saved chat identifier if available.</param>
    /// <param name="exchange">One-based turn number.</param>
    public static MemorySuggestion? Detect(string profile, string message, Guid? chat, int exchange)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profile);
        ArgumentNullException.ThrowIfNull(message);
        var text = message.Trim().TrimEnd('.');
        if (message.Trim().Length > MemoryOptions.MAX_TEXT_LENGTH || text.Any(char.IsControl)
            || text.IndexOfAny(_punctuation) >= 0
            || _excluded.Any(word => text.Contains(word, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }
        foreach (var (kind, prefixes) in _cues)
        {
            if (prefixes.Any(prefix => text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && !text.AsSpan(prefix.Length).IsWhiteSpace()))
            {
                return new MemorySuggestion(profile, kind, message.Trim(), chat, exchange);
            }
        }
        return null;
    }

    private static readonly char[] _punctuation = ['?', '!', '.', ';', '@', '=', '`', '/'];
    private static readonly string[] _excluded =
    [
        "password", "token", "secret", "api key", "api_key", "private key", "sk-", "credential",
        "парол", "токен", "секрет", "ключ", "don't remember", "do not remember", "не запоминай"
    ];
    private static readonly (string Kind, string[] Prefixes)[] _cues =
    [
        ("preference", ["I prefer ", "I like ", "Я предпочитаю ", "Мне нравится "]),
        ("decision", ["I decided ", "We decided ", "Я решил ", "Я решила ", "Мы решили "]),
        ("episode", ["I tried ", "I learned ", "We tried ", "Я пробовал ", "Я пробовала ", "Мы пробовали "]),
        ("fact", ["I live in ", "I work at ", "My name is ", "Я живу в ", "Я работаю в ", "Меня зовут "])
    ];
}
