using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace SimpleAgent.Hosting;

/// <summary>Owns the app server process, JSON message correlation and session usage notifications.</summary>
internal sealed class CodexProtocol : IDisposable
{
    internal CodexProtocol()
    {
    }

    internal CodexProtocol(TextReader input, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        _input = input;
        _output = output;
    }

    internal async Task InitializeAsync(CancellationToken token)
    {
        if (!_initialized)
        {
            if (_input is null)
            {
                _server = StartServer();
                _input = _server.StandardOutput;
                _output = _server.StandardInput;
            }
            await CallAsync(INITIALIZE, new { clientInfo = new { name = "simpleagent", version = "1.0" } }, token);
            await WriteAsync(new { method = "initialized" }, token);
            _initialized = true;
        }
    }

    internal void BeginTurn(bool resumed, string? thread = null)
    {
        _thread = thread;
        _turn = null;
        _resumed = resumed;
        _priorTokens = null;
        _lastTotal = null;
        _events.Clear();
        Tokens = null;
    }

    internal async Task<JsonElement> CallAsync(string method, object parameters, CancellationToken token)
    {
        if (method == START_LOGIN)
        {
            _login = null;
            _events.Clear();
        }
        int id = ++_id;
        await WriteAsync(new { id, method, @params = parameters }, token);
        var result = await ReceiveAsync(id, null, token);
        if (method == START_TURN && result.TryGetProperty(TURN, out var turn))
        {
            _turn = turn.GetProperty(ID_KEY).GetString();
            ArgumentException.ThrowIfNullOrWhiteSpace(_turn);
        }
        if (method == START_LOGIN && result.TryGetProperty(LOGIN_ID, out var login))
        {
            _login = login.GetString();
            ArgumentException.ThrowIfNullOrWhiteSpace(_login);
        }
        return result;
    }

    private Task WriteAsync(object message, CancellationToken token) =>
        _output!.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), token);

    internal async Task<JsonElement> ReceiveAsync(int? id, string? notification, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            JsonElement message;
            if (id is null && _events.TryDequeue(out var pending))
            {
                message = pending;
            }
            else
            {
                var line = await _input!.ReadLineAsync(token)
                    ?? throw new IOException("Codex App Server exited. Check your Codex CLI installation.");
                try
                {
                    using var document = JsonDocument.Parse(line, _messageOptions);
                    message = document.RootElement.Clone();
                }
                catch (JsonException error)
                {
                    Tokens = null;
                    SimpleAgent.Models.Runs.FailedUsage.Attach(error, null, null, null);
                    throw;
                }
            }
            if (message.TryGetProperty(ID_KEY, out var key))
            {
                if (message.TryGetProperty(METHOD, out _))
                {
                    throw new InvalidOperationException(
                        "Unexpected Codex tool request. Only SimpleAgent may dispatch tools.");
                }

                if (key.GetInt32() == id)
                {
                    if (message.TryGetProperty(ERROR_KEY, out var error))
                    {
                        throw new InvalidOperationException(error.GetProperty(MESSAGE_KEY).GetString());
                    }

                    return message.GetProperty(RESULT_KEY);
                }
            }
            else if (message.TryGetProperty(METHOD, out var method))
            {
                string? name = method.GetString();
                if (name == LOGIN_COMPLETED)
                {
                    if (id.HasValue)
                    {
                        Enqueue(message);
                        continue;
                    }
                    var result = message.GetProperty(PARAMETERS);
                    if (notification == LOGIN_COMPLETED && (_login is null
                        || result.TryGetProperty(LOGIN_ID, out var login) && login.GetString() == _login))
                    {
                        return result;
                    }
                    continue;
                }
                if (name is ITEM_COMPLETED or TURN_COMPLETED or USAGE_UPDATED)
                {
                    if (id.HasValue)
                    {
                        Enqueue(message);
                        continue;
                    }
                    var data = message.GetProperty(PARAMETERS);
                    if (notification is not null || !MatchesTurn(data))
                    {
                        continue;
                    }
                    if (name == USAGE_UPDATED)
                    {
                        RecordUsage(data);
                        continue;
                    }
                    return message;
                }
                if (notification is not null && name == notification)
                {
                    return message.GetProperty(PARAMETERS);
                }
            }
        }
    }

    private void Enqueue(JsonElement message)
    {
        if (_events.Count >= MAX_PENDING_EVENTS)
        {
            throw new InvalidDataException("Too many Codex events before the server acknowledgement.");
        }
        _events.Enqueue(message);
    }

    private bool MatchesTurn(JsonElement data)
    {
        if (_thread is not null && data.TryGetProperty(THREAD_ID, out var thread) && thread.GetString() != _thread)
        {
            return false;
        }
        // Older servers acknowledge a turn with an empty result and omit the turn identifiers.
        if (_turn is null)
        {
            return true;
        }
        bool tagged = data.TryGetProperty(TURN_ID, out var id);
        if (tagged && id.GetString() != _turn)
        {
            return false;
        }
        return data.TryGetProperty(TURN, out var turn)
            ? turn.TryGetProperty(ID_KEY, out var nested) && nested.GetString() == _turn : tagged;
    }

    private void RecordUsage(JsonElement data)
    {
        if (!data.TryGetProperty(TOKEN_USAGE_KEY, out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return;
        }
        Tokens = null;
        long total = usage.GetProperty(TOTAL_KEY).GetProperty(TOTAL_TOKENS).GetInt64();
        long? recent = usage.TryGetProperty(LAST_KEY, out var last) && last.ValueKind != JsonValueKind.Null
            ? last.GetProperty(TOTAL_TOKENS).GetInt64() : null;
        if (total < 0 || total < _lastTotal || recent < 0 || recent > total)
        {
            throw new InvalidDataException("Inconsistent Codex token usage.");
        }
        // Only the first update can establish the cost before a resumed turn.
        if (_lastTotal is null)
        {
            _priorTokens = _resumed ? total - recent : 0;
        }
        _lastTotal = total;
        Tokens = total - _priorTokens;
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
        _events.Clear();
        _login = null;
        _initialized = false;
        _input = null;
        _output = null;
        if (server is { HasExited: false })
        {
            server.Kill(entireProcessTree: true);
        }
    }

    internal long? Tokens { get; private set; }
    private static readonly JsonDocumentOptions _messageOptions = new() { AllowDuplicateProperties = false };
    internal const string LOGOUT = "account/logout";
    internal const string LIST_MODELS = "model/list";
    internal const string READ_LIMITS = "account/rateLimits/read";
    internal const string START_THREAD = "thread/start";
    internal const string RESUME_THREAD = "thread/resume";
    internal const string READ_ACCOUNT = "account/read";
    internal const string INITIALIZE = "initialize";
    internal const string START_LOGIN = "account/login/start";
    internal const string LOGIN_COMPLETED = "account/login/completed";
    private const string LOGIN_ID = "loginId";
    private string? _login;
    internal const string START_TURN = "turn/start";
    private const string USAGE_UPDATED = "thread/tokenUsage/updated";
    private const string THREAD_ID = "threadId";
    private const string TURN_ID = "turnId";
    private const string TURN = "turn";
    private string? _thread;
    private string? _turn;
    private const int MAX_PENDING_EVENTS = 256;
    private readonly Queue<JsonElement> _events = new();
    private TextReader? _input;
    private TextWriter? _output;
    private Process? _server;
    private bool _initialized;
    private bool _resumed;
    private long? _priorTokens;
    private long? _lastTotal;
    private int _id;
    private const string TOTAL_TOKENS = "totalTokens";
    internal const string METHOD = "method";
    internal const string PARAMETERS = "params";
    internal const string ITEM_COMPLETED = "item/completed";
    private const string TURN_COMPLETED = "turn/completed";
    internal const string ERROR_KEY = "error";
    internal const string ID_KEY = "id";
    private const string LAST_KEY = "last";
    internal const string MESSAGE_KEY = "message";
    private const string RESULT_KEY = "result";
    private const string TOKEN_USAGE_KEY = "tokenUsage";
    private const string TOTAL_KEY = "total";
}
