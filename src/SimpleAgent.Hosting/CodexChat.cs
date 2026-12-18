using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace SimpleAgent.Hosting;

/// <summary>Runs a model conversation through the local Codex App Server.</summary>
internal sealed class CodexChat : ISubscriptionAccount
{
    internal CodexChat()
    {
        _protocol = new CodexProtocol();
    }

    internal CodexChat(TextReader input, TextWriter output, Action<Uri>? openBrowser = null)
    {
        _protocol = new CodexProtocol(input, output);
        _openBrowser = openBrowser ?? OpenBrowser;
    }

    Task ISubscriptionAccount.CheckAccountAsync(CancellationToken token) => CheckAccountAsync(token);
    Task ISubscriptionAccount.LoginAsync(CancellationToken token) => LoginAsync(token);
    Task ISubscriptionAccount.LogoutAsync(CancellationToken token) => LogoutAsync(token);
    async Task<IReadOnlyList<ChatModel>> ISubscriptionAccount.ModelsAsync(CancellationToken token) =>
        await ModelsAsync(token);
    async Task<IReadOnlyList<ChatLimit>> ISubscriptionAccount.LimitsAsync(CancellationToken token) =>
        await LimitsAsync(token);
    string? ISubscriptionAccount.Account => Account;
    string? ISubscriptionAccount.Plan => Plan;

    internal string? Account { get; private set; }
    internal string? Plan { get; private set; }

    internal async Task<string> LoginAsync(CancellationToken token) =>
        await CheckAccountAsync(token, true) ?? throw new InvalidOperationException("ChatGPT sign-in failed.");

    internal async Task LogoutAsync(CancellationToken token)
    {
        if (await CheckAccountAsync(token) is not null)
        {
            await _protocol.CallAsync(CodexProtocol.LOGOUT, new { }, token);
        }

        Account = Plan = null;
        Dispose();
    }

    internal async Task<string?> CheckAccountAsync(CancellationToken token, bool interactive = false)
    {
        await _protocol.InitializeAsync(token);
        var account = (await _protocol.CallAsync(CodexProtocol.READ_ACCOUNT, new { refreshToken = false }, token))
            .GetProperty(ACCOUNT);
        Account = Plan = null;
        if (!interactive && account.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (account.ValueKind == JsonValueKind.Null)
        {
            var login = await _protocol.CallAsync(CodexProtocol.START_LOGIN, new { type = CHATGPT }, token);
            var url = new Uri(login.GetProperty(AUTH_URL_KEY).GetString()!);
            if (url.Scheme != Uri.UriSchemeHttps)
            {
                throw new InvalidOperationException("Expected HTTPS for ChatGPT sign-in.");
            }

            _openBrowser(url);
            var result = await _protocol.ReceiveAsync(null, CodexProtocol.LOGIN_COMPLETED, token);
            if (!result.GetProperty(SUCCESS_KEY).GetBoolean())
            {
                throw new InvalidOperationException("ChatGPT sign-in failed. Please try again.");
            }

            account = (await _protocol.CallAsync(CodexProtocol.READ_ACCOUNT, new { refreshToken = false }, token))
            .GetProperty(ACCOUNT);
        }

        if (account.ValueKind != JsonValueKind.Object || account.GetProperty(TYPE_KEY).GetString() != CHATGPT)
        {
            throw new InvalidOperationException("A ChatGPT subscription login is required.");
        }

        Plan = account.GetProperty(PLAN_TYPE_KEY).GetString();
        Account = account.GetProperty(EMAIL_KEY).GetString();
        if (string.IsNullOrWhiteSpace(Account))
        {
            throw new InvalidOperationException("The ChatGPT account could not be identified.");
        }
        return Account + " · " + Plan;
    }

    internal async Task<List<ChatModel>> ModelsAsync(CancellationToken token)
    {
        List<ChatModel> models = [];
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        var identifiers = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        do
        {
            var page = await _protocol.CallAsync(CodexProtocol.LIST_MODELS,
                new { cursor, includeHidden = false }, token);
            foreach (var item in page.GetProperty(DATA_KEY).EnumerateArray())
            {
                if (item.TryGetProperty(HIDDEN_KEY, out var hidden) && hidden.GetBoolean())
                {
                    continue;
                }

                string? id = item.GetProperty(MODEL_KEY).GetString();
                string? display = item.GetProperty(DISPLAY_NAME_KEY).GetString();
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(display) || !identifiers.Add(id))
                {
                    throw new InvalidDataException("Expected a unique Codex model ID and a display name.");
                }
                var levels = item.TryGetProperty(SUPPORTED_REASONING_EFFORTS_KEY, out var options)
                    && options.ValueKind == JsonValueKind.Array
                    ? options.EnumerateArray().Select(o => o.GetProperty(REASONING_EFFORT_KEY).GetString()!)
                        .Where(level => !string.IsNullOrWhiteSpace(level)).Distinct().ToArray()
                    : [];
                models.Add(new ChatModel(id, display, item.GetProperty(IS_DEFAULT_KEY).GetBoolean())
                {
                    Efforts = [.. levels],
                    DefaultEffort = item.TryGetProperty(DEFAULT_REASONING_EFFORT_KEY, out var level)
                        ? level.GetString() : null
                });
            }

            cursor = page.TryGetProperty(NEXT_CURSOR_KEY, out var next) ? next.GetString() : null;
            if (!string.IsNullOrEmpty(cursor) && (!cursors.Add(cursor) || cursors.Count >= MAX_CATALOG_PAGES))
            {
                throw new InvalidDataException("Codex returned a repeated cursor or too many model pages.");
            }
        }
        while (!string.IsNullOrEmpty(cursor));

        return models;
    }

    internal async Task<List<ChatLimit>> LimitsAsync(CancellationToken token)
    {
        var result = await _protocol.CallAsync(CodexProtocol.READ_LIMITS, new { }, token);
        var limits = result.GetProperty(RATE_LIMITS_KEY);
        List<ChatLimit> windows = [];
        foreach (string key in new[] { "primary", "secondary" })
        {
            if (!limits.TryGetProperty(key, out var window) || window.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            int? minutes = window.TryGetProperty(WINDOW_DURATION_MINS_KEY, out var duration)
                && duration.ValueKind == JsonValueKind.Number ? duration.GetInt32() : null;
            DateTimeOffset? reset = window.TryGetProperty(RESETS_AT_KEY, out var timestamp)
                && timestamp.ValueKind == JsonValueKind.Number
                ? DateTimeOffset.FromUnixTimeSeconds(timestamp.GetInt64()) : null;
            windows.Add(new ChatLimit(minutes,
                Math.Clamp(FULL_PERCENT - window.GetProperty(USED_PERCENT_KEY).GetDouble(),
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
        bool continuing = _thread is not null;
        if (_thread is null)
        {
            string? resume = ResolveThread(previous, checkpoint);
            continuing = resume is not null;
            var config = new Dictionary<string, object>
            {
                [WEB_SEARCH_KEY] = web ? "live" : "disabled",
                [SKILLS_KEY] = new { include_instructions = false },
                [FEATURES_KEY] = new { shell_tool = false, apps = false, plugins = false, multi_agent = false }
            };
            if (web)
            {
                config[TOOLS_KEY] = new { web_search = new { context_size = "low" } };
            }
            var settings = new Dictionary<string, object?>
            {
                [SANDBOX_KEY] = "read-only",
                [APPROVAL_POLICY_KEY] = "never",
                [BASE_INSTRUCTIONS_KEY] = instructions
                    ?? "Answer as a text chat assistant. Do not inspect local files.",
                [CONFIG_KEY] = config
            };
            if (resume is null)
            {
                settings[EPHEMERAL_KEY] = !persist;
            }
            else
            {
                settings[THREAD_ID] = resume;
            }
            var method = resume is null ? CodexProtocol.START_THREAD : CodexProtocol.RESUME_THREAD;
            var start = await _protocol.CallAsync(method, settings, token);
            var confirmed = start.GetProperty(THREAD_KEY).GetProperty(CodexProtocol.ID_KEY).GetString();
            if (string.IsNullOrWhiteSpace(confirmed) || resume is not null && resume != confirmed)
            {
                throw new InvalidDataException("Codex did not confirm the requested thread.");
            }
            _thread = confirmed;
        }

        var request = new Dictionary<string, object?>
        {
            [THREAD_ID] = _thread,
            [INPUT_KEY] = new object[] { new { type = "text", text } }.Concat(media ?? [])
        };
        if (model is not null)
        {
            request[MODEL_KEY] = model;
        }

        if (effort is not null)
        {
            request[EFFORT_KEY] = effort;
        }

        if (schema is not null)
        {
            request[OUTPUT_SCHEMA_KEY] = schema;
        }
        Searches = 0;
        _sources.Clear();
        _protocol.BeginTurn(continuing, _thread);
        await _protocol.CallAsync(CodexProtocol.START_TURN, request, token);
        return await ReadAnswerAsync(token);
    }

    private async Task<string> ReadAnswerAsync(CancellationToken token)
    {
        string? answer = null;
        while (true)
        {
            var message = await _protocol.ReceiveAsync(null, null, token);
            var data = message.GetProperty(CodexProtocol.PARAMETERS);
            if (message.GetProperty(CodexProtocol.METHOD).GetString() == CodexProtocol.ITEM_COMPLETED)
            {
                var item = data.GetProperty(ITEM_KEY);
                if (item.GetProperty(TYPE_KEY).GetString() == "webSearch")
                {
                    Searches++;
                    if (item.TryGetProperty(ACTION_KEY, out var action) && action.ValueKind == JsonValueKind.Object
                        && action.TryGetProperty(URL_KEY, out var source)
                        && Uri.TryCreate(source.GetString(), UriKind.Absolute, out var url)
                        && url.Scheme is "http" or "https")
                    {
                        _sources.Add(url.AbsoluteUri);
                    }
                }
                if (item.GetProperty(TYPE_KEY).GetString() == "agentMessage")
                {
                    answer = item.GetProperty(TEXT_KEY).GetString();
                }
            }
            else
            {
                var turn = data.GetProperty(TURN_KEY);
                if (turn.GetProperty(STATUS_KEY).GetString() != "completed")
                {
                    throw new InvalidOperationException(turn.TryGetProperty(CodexProtocol.ERROR_KEY, out var error)
                        && error.ValueKind == JsonValueKind.Object
                            ? error.GetProperty(CodexProtocol.MESSAGE_KEY).GetString()
                        : "Codex turn interrupted.");
                }

                return answer ?? throw new InvalidOperationException("Codex returned no text.");
            }
        }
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

    /// <summary>Stops the local process and ends the temporary conversation.</summary>
    public void Dispose()
    {
        _protocol.Dispose();
        _thread = null;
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
    internal System.Collections.Immutable.ImmutableArray<string> Sources => [.. _sources];
    internal long? Tokens => _protocol.Tokens;
    private readonly CodexProtocol _protocol;
    private const int MAX_CATALOG_PAGES = 100;
    private const string WEB_SEARCH_KEY = "web_search";
    private const string SKILLS_KEY = "skills";
    private const string FEATURES_KEY = "features";
    private const string TOOLS_KEY = "tools";
    private const string SANDBOX_KEY = "sandbox";
    private const string APPROVAL_POLICY_KEY = "approvalPolicy";
    private const string BASE_INSTRUCTIONS_KEY = "baseInstructions";
    private const string CONFIG_KEY = "config";
    private const string EPHEMERAL_KEY = "ephemeral";
    private const string INPUT_KEY = "input";
    private const string EFFORT_KEY = "effort";
    private const string OUTPUT_SCHEMA_KEY = "outputSchema";
    private const string THREAD_ID = "threadId";
    private const string ACCOUNT = "account";
    private const string CHATGPT = "chatgpt";
    private const int FULL_PERCENT = 100;
    private readonly HashSet<string> _sources = [];
    private readonly Action<Uri> _openBrowser = OpenBrowser;
    private string? _thread;

    private const string ACTION_KEY = "action";
    private const string AUTH_URL_KEY = "authUrl";
    private const string DATA_KEY = "data";
    private const string DEFAULT_REASONING_EFFORT_KEY = "defaultReasoningEffort";
    private const string DISPLAY_NAME_KEY = "displayName";
    private const string EMAIL_KEY = "email";
    private const string HIDDEN_KEY = "hidden";
    private const string IS_DEFAULT_KEY = "isDefault";
    private const string ITEM_KEY = "item";
    private const string MODEL_KEY = "model";
    private const string NEXT_CURSOR_KEY = "nextCursor";
    private const string PLAN_TYPE_KEY = "planType";
    private const string RATE_LIMITS_KEY = "rateLimits";
    private const string REASONING_EFFORT_KEY = "reasoningEffort";
    private const string RESETS_AT_KEY = "resetsAt";
    private const string STATUS_KEY = "status";
    private const string SUCCESS_KEY = "success";
    private const string SUPPORTED_REASONING_EFFORTS_KEY = "supportedReasoningEfforts";
    private const string TEXT_KEY = "text";
    private const string THREAD_KEY = "thread";
    private const string TURN_KEY = "turn";
    private const string TYPE_KEY = "type";
    private const string URL_KEY = "url";
    private const string USED_PERCENT_KEY = "usedPercent";
    private const string WINDOW_DURATION_MINS_KEY = "windowDurationMins";
}
