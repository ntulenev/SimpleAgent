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
            await CallAsync("initialize", new { clientInfo = new { name = "simpleagent", version = "1.0" } }, token);
            await WriteAsync(new { method = "initialized" }, token);
            _initialized = true;
        }
    }

    internal void BeginTurn(bool resumed)
    {
        _resumed = resumed;
        _priorTokens = null;
        _events.Clear();
        Tokens = null;
    }

    internal async Task<JsonElement> CallAsync(string method, object parameters, CancellationToken token)
    {
        int id = ++_id;
        await WriteAsync(new { id, method, @params = parameters }, token);
        return await ReceiveAsync(id, null, token);
    }

    private Task WriteAsync(object message, CancellationToken token) =>
        _output!.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), token);

    internal async Task<JsonElement> ReceiveAsync(int? id, string? notification, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (id is null && notification is null && _events.TryDequeue(out var pending))
        {
            return pending;
        }
        while (await _input!.ReadLineAsync().WaitAsync(token) is { } line)
        {
            var message = JsonSerializer.Deserialize<JsonElement>(line);
            if (message.TryGetProperty(METHOD, out var method) && method.GetString() == "thread/tokenUsage/updated"
                && message.GetProperty(PARAMETERS).TryGetProperty(TOKEN_USAGE_KEY, out var usage)
                && usage.ValueKind == JsonValueKind.Object)
            {
                long total = usage.GetProperty(TOTAL_KEY).GetProperty(TOTAL_TOKENS).GetInt64();
                if (_resumed && usage.TryGetProperty(LAST_KEY, out var last))
                {
                    _priorTokens ??= total - last.GetProperty(TOTAL_TOKENS).GetInt64();
                }
                Tokens = total - (_priorTokens ?? 0);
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
            else if (id.HasValue && method.ValueKind == JsonValueKind.String
                && method.GetString() is ITEM_COMPLETED or TURN_COMPLETED)
            {
                if (_events.Count >= MAX_PENDING_EVENTS)
                {
                    throw new InvalidDataException("Too many Codex events before the server acknowledgement.");
                }
                _events.Enqueue(message);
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
        if (server is { HasExited: false })
        {
            server.Kill(entireProcessTree: true);
        }
    }

    internal long? Tokens { get; private set; }
    private const int MAX_PENDING_EVENTS = 256;
    private readonly Queue<JsonElement> _events = new();
    private TextReader? _input;
    private TextWriter? _output;
    private Process? _server;
    private bool _initialized;
    private bool _resumed;
    private long? _priorTokens;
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
