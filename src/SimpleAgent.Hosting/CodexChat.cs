using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace SimpleAgent.Hosting;

/// <summary>Runs a model conversation through the local Codex App Server.</summary>
internal sealed class CodexChat : IDisposable
{
    internal CodexChat()
    {
    }

    internal CodexChat(TextReader input, TextWriter output, Action<Uri>? openBrowser = null)
    {
        _input = input;
        _output = output;
        _openBrowser = openBrowser ?? OpenBrowser;
    }

    internal string? Account { get; private set; }
    internal string? Plan { get; private set; }

    internal async Task<string> LoginAsync(CancellationToken token) =>
        await CheckAccountAsync(token, true) ?? throw new InvalidOperationException("ChatGPT sign-in failed.");

    internal async Task LogoutAsync(CancellationToken token)
    {
        if (await CheckAccountAsync(token) is not null)
        {
            await CallAsync("account/logout", new { }, token);
        }

        Account = Plan = null;
        Dispose();
    }

    internal async Task<string?> CheckAccountAsync(CancellationToken token, bool interactive = false)
    {
        if (!_initialized)
        {
            if (_input is null)
            {
                _server = StartServer();
                _input = _server.StandardOutput;
                _output = _server.StandardInput;
            }
            await CallAsync("initialize", new { clientInfo = new { name = "simpleagent", version = "1.0" } }, token);
            await WriteAsync(new { method = "initialized" }, token);
            _initialized = true;
        }

        var account = (await CallAsync(READ_ACCOUNT, new { refreshToken = false }, token)).GetProperty(ACCOUNT);
        Account = Plan = null;
        if (!interactive && account.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (account.ValueKind == JsonValueKind.Null)
        {
            var login = await CallAsync("account/login/start", new { type = CHATGPT }, token);
            var url = new Uri(login.GetProperty("authUrl").GetString()!);
            if (url.Scheme != Uri.UriSchemeHttps)
            {
                throw new InvalidOperationException("Expected HTTPS for ChatGPT sign-in.");
            }

            _openBrowser(url);
            var result = await ReceiveAsync(null, "account/login/completed", token);
            if (!result.GetProperty("success").GetBoolean())
            {
                throw new InvalidOperationException("ChatGPT sign-in failed. Please try again.");
            }

            account = (await CallAsync(READ_ACCOUNT, new { refreshToken = false }, token)).GetProperty(ACCOUNT);
        }

        if (account.ValueKind != JsonValueKind.Object || account.GetProperty("type").GetString() != CHATGPT)
        {
            throw new InvalidOperationException("A ChatGPT subscription login is required.");
        }

        Plan = account.GetProperty("planType").GetString();
        Account = account.GetProperty("email").GetString();
        if (string.IsNullOrWhiteSpace(Account))
        {
            throw new InvalidOperationException("The ChatGPT account could not be identified.");
        }
        return Account + " · " + Plan;
    }

    internal async Task<List<ChatModel>> ModelsAsync(CancellationToken token)
    {
        List<ChatModel> models = [];
        string? cursor = null;
        do
        {
            var page = await CallAsync("model/list", new { cursor, includeHidden = false }, token);
            foreach (var item in page.GetProperty("data").EnumerateArray())
            {
                if (item.TryGetProperty("hidden", out var hidden) && hidden.GetBoolean())
                {
                    continue;
                }

                var levels = item.TryGetProperty("supportedReasoningEfforts", out var options)
                    && options.ValueKind == JsonValueKind.Array
                    ? options.EnumerateArray().Select(o => o.GetProperty("reasoningEffort").GetString()!)
                        .Where(level => !string.IsNullOrWhiteSpace(level)).Distinct().ToArray()
                    : [];
                models.Add(new ChatModel(item.GetProperty("model").GetString()!,
                    item.GetProperty("displayName").GetString()!, item.GetProperty("isDefault").GetBoolean())
                {
                    Efforts = levels,
                    DefaultEffort = item.TryGetProperty("defaultReasoningEffort", out var level)
                        ? level.GetString() : null
                });
            }

            cursor = page.TryGetProperty("nextCursor", out var next) ? next.GetString() : null;
        }
        while (!string.IsNullOrEmpty(cursor));

        return models;
    }

    internal async Task<List<ChatLimit>> LimitsAsync(CancellationToken token)
    {
        var result = await CallAsync("account/rateLimits/read", new { }, token);
        var limits = result.GetProperty("rateLimits");
        List<ChatLimit> windows = [];
        foreach (string key in new[] { "primary", "secondary" })
        {
            if (!limits.TryGetProperty(key, out var window) || window.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            int? minutes = window.TryGetProperty("windowDurationMins", out var duration)
                && duration.ValueKind == JsonValueKind.Number ? duration.GetInt32() : null;
            DateTimeOffset? reset = window.TryGetProperty("resetsAt", out var timestamp)
                && timestamp.ValueKind == JsonValueKind.Number
                ? DateTimeOffset.FromUnixTimeSeconds(timestamp.GetInt64()) : null;
            windows.Add(new ChatLimit(minutes, Math.Clamp(FULL_PERCENT - window.GetProperty("usedPercent").GetDouble(),
                0, FULL_PERCENT), reset));
        }

        return windows;
    }

    internal async Task<string> SendAsync(string text, CancellationToken token, string? model = null,
        string? effort = null, string? instructions = null, object? schema = null,
        IReadOnlyList<object>? media = null, bool web = false, bool persist = false, string? previous = null,
        bool checkpoint = false, Action<string>? verifyAccount = null)
    {
        await LoginAsync(token);
        verifyAccount?.Invoke(Account!);
        if (_thread is null)
        {
            string? resume = ResolveThread(previous, checkpoint);
            var config = new Dictionary<string, object>
            {
                ["web_search"] = web ? "live" : "disabled",
                ["skills"] = new { include_instructions = false },
                ["features"] = new { shell_tool = false, apps = false, plugins = false, multi_agent = false }
            };
            if (web)
            {
                config["tools"] = new { web_search = new { context_size = "low" } };
            }
            var settings = new Dictionary<string, object?>
            {
                ["sandbox"] = "read-only",
                ["approvalPolicy"] = "never",
                ["baseInstructions"] = instructions ?? "Answer as a text chat assistant. Do not inspect local files.",
                ["config"] = config
            };
            if (resume is null)
            {
                settings["ephemeral"] = !persist;
            }
            else
            {
                settings[THREAD_ID] = resume;
            }
            var start = await CallAsync(resume is null ? "thread/start" : "thread/resume", settings, token);
            _thread = start.GetProperty("thread").GetProperty("id").GetString();
        }

        var request = new Dictionary<string, object?>
        {
            [THREAD_ID] = _thread,
            ["input"] = new object[] { new { type = "text", text } }.Concat(media ?? [])
        };
        if (model is not null)
        {
            request["model"] = model;
        }

        if (effort is not null)
        {
            request["effort"] = effort;
        }

        if (schema is not null)
        {
            request["outputSchema"] = schema;
        }
        _resumed = previous is not null;
        Tokens = null;
        await CallAsync("turn/start", request, token);
        return await ReadAnswerAsync(token);
    }

    private async Task<string> ReadAnswerAsync(CancellationToken token)
    {
        string? answer = null;
        while (true)
        {
            var message = await ReceiveAsync(null, null, token);
            var data = message.GetProperty(PARAMETERS);
            if (message.GetProperty(METHOD).GetString() == ITEM_COMPLETED)
            {
                var item = data.GetProperty("item");
                if (item.GetProperty("type").GetString() == "webSearch")
                {
                    Searches++;
                    if (item.TryGetProperty("action", out var action) && action.ValueKind == JsonValueKind.Object
                        && action.TryGetProperty("url", out var source)
                        && Uri.TryCreate(source.GetString(), UriKind.Absolute, out var url)
                        && url.Scheme is "http" or "https")
                    {
                        Sources.Add(url.AbsoluteUri);
                    }
                }
                if (item.GetProperty("type").GetString() == "agentMessage")
                {
                    answer = item.GetProperty("text").GetString();
                }
            }
            else
            {
                var turn = data.GetProperty("turn");
                if (turn.GetProperty("status").GetString() != "completed")
                {
                    throw new InvalidOperationException(turn.TryGetProperty("error", out var error)
                        && error.ValueKind == JsonValueKind.Object ? error.GetProperty("message").GetString()
                        : "Codex turn interrupted.");
                }

                return answer ?? throw new InvalidOperationException("Codex returned no text.");
            }
        }
    }

    private async Task<JsonElement> CallAsync(string method, object parameters, CancellationToken token)
    {
        int id = ++_id;
        await WriteAsync(new { id, method, @params = parameters }, token);
        return await ReceiveAsync(id, null, token);
    }

    private Task WriteAsync(object message, CancellationToken token) =>
        _output!.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), token);

    private async Task<JsonElement> ReceiveAsync(int? id, string? notification, CancellationToken token)
    {
        while (await _input!.ReadLineAsync().WaitAsync(token) is { } line)
        {
            var message = JsonSerializer.Deserialize<JsonElement>(line);
            if (message.TryGetProperty(METHOD, out var method) && method.GetString() == "thread/tokenUsage/updated"
                && message.GetProperty(PARAMETERS).TryGetProperty("tokenUsage", out var usage)
                && usage.ValueKind == JsonValueKind.Object)
            {
                long total = usage.GetProperty("total").GetProperty(TOTAL_TOKENS).GetInt64();
                if (_resumed && usage.TryGetProperty("last", out var last))
                {
                    _priorTokens ??= total - last.GetProperty(TOTAL_TOKENS).GetInt64();
                }
                Tokens = total - (_priorTokens ?? 0);
            }
            if (message.TryGetProperty("id", out var key))
            {
                if (message.TryGetProperty(METHOD, out _))
                {
                    throw new InvalidOperationException(
                        "Unexpected Codex tool request. Only SimpleAgent may dispatch tools.");
                }

                if (key.GetInt32() == id)
                {
                    if (message.TryGetProperty("error", out var error))
                    {
                        throw new InvalidOperationException(error.GetProperty("message").GetString());
                    }

                    return message.GetProperty("result");
                }
            }
            else if (id is null && message.TryGetProperty(METHOD, out var name))
            {
                if (notification is null && name.GetString() is ITEM_COMPLETED or TURN_COMPLETED)
                {
                    return message;
                }

                if (name.GetString() == notification)
                {
                    return message.GetProperty(PARAMETERS);
                }
            }
        }

        throw new IOException("Codex App Server exited. Check your Codex CLI installation.");
    }

    private static void OpenBrowser(Uri url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception)
        {
            throw new InvalidOperationException("Could not open the browser for ChatGPT sign-in.");
        }
    }

    private static Process StartServer()
    {
        string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SimpleAgent", "Codex");
        var info = new ProcessStartInfo("codex", "app-server")
        {
            WorkingDirectory = Directory.CreateDirectory(Path.Combine(home, "chat")).FullName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8
        };
        info.Environment["CODEX_HOME"] = home;
        info.Environment.Remove("OPENAI_API_KEY");
        info.Environment.Remove("CODEX_API_KEY");
        try
        {
            return Process.Start(info)!;
        }
        catch (Win32Exception)
        {
            throw new InvalidOperationException("Install Codex CLI and make codex available on PATH.");
        }
    }

    /// <summary>Stops the local process and ends the temporary conversation.</summary>
    public void Dispose()
    {
        using var server = _server;
        _server = null;
        _initialized = false;
        _input = null;
        _output = null;
        _thread = null;
        if (server is { HasExited: false })
        {
            server.Kill(entireProcessTree: true);
        }
    }

    internal string? ThreadReference => _thread is { } id && Account is { } account ? BindThread(account, id) : null;

    internal static string BindThread(string account, string id) => ProviderIdentity.AccountKey(account) + ":" + id;

    private string? ResolveThread(string? previous, bool checkpoint)
    {
        if (previous is null)
        {
            return null;
        }
        // Идентификатор без подтверждённого владельца нельзя передавать в thread/resume.
        int separator = previous.IndexOf(':');
        if (separator >= 0)
        {
            string id = previous[(separator + 1)..];
            if (Guid.TryParseExact(id, "D", out _) && previous == BindThread(Account!, id))
            {
                return id;
            }
        }
        return checkpoint
            ? throw new InvalidDataException("This Codex checkpoint is not bound to the signed-in ChatGPT account.")
            : null;
    }
    internal int Searches { get; private set; }
    internal HashSet<string> Sources { get; } = [];
    internal long? Tokens { get; private set; }
    private const string THREAD_ID = "threadId";
    private const string TOTAL_TOKENS = "totalTokens";
    private const string METHOD = "method";
    private const string PARAMETERS = "params";
    private const string ITEM_COMPLETED = "item/completed";
    private const string TURN_COMPLETED = "turn/completed";
    private const string READ_ACCOUNT = "account/read";
    private const string ACCOUNT = "account";
    private const string CHATGPT = "chatgpt";
    private const int FULL_PERCENT = 100;
    private readonly Action<Uri> _openBrowser = OpenBrowser;
    private TextReader? _input;
    private TextWriter? _output;
    private bool _initialized;
    private Process? _server;
    private string? _thread;
    private bool _resumed;
    private long? _priorTokens;
    private int _id;
}
