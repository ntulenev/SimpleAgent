using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;
using SimpleAgent.Logic;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using SimpleAgent.OpenAI;

namespace SimpleAgent.Durability;

/// <summary>Exclusively owns an atomic checkpoint for one command and refuses ambiguous effect retries.</summary>
internal sealed class FileRunJournal : IRunJournal, IDisposable
{
    /// <summary>Captures the command, provider and policy settings used to verify a continuation.</summary>
    /// <param name="journal">The local checkpoint name and requested mode.</param>
    /// <param name="run">The immutable limits and permissions for the task.</param>
    /// <param name="provider">The provider settings. Credentials stay out of the checkpoint.</param>
    /// <param name="client">The active model connection for verifying Codex checkpoints.</param>
    public FileRunJournal(IOptions<JournalOptions> journal, IOptions<RunOptions> run, IOptions<OpenAiOptions> provider,
        IChatClient? client = null)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(provider);
        _options = journal.Value;
        _run = run.Value;
        _provider = provider.Value;
        if (_provider.UseCodex)
        {
            _identitySource = client?.GetService<IProviderIdentitySource>()
                ?? throw new InvalidOperationException("The Codex checkpoint client is unavailable.");
        }
        if (!_options.IsValid || _provider.ChatEndpoint is not null)
        {
            throw new ArgumentException("Invalid checkpoint or provider.");
        }
        string prefix = _provider.UseCodex ? "codex" : "run";
        _path = Path.Combine(_options.Root, $"{prefix}-{_options.Name}.json");
    }

    /// <inheritdoc/>
    public async ValueTask OpenAsync(AgentTask task, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(task);
        token.ThrowIfCancellationRequested();
        var identity = _identitySource is null ? ProviderIdentity.Api(_provider)
            : await _identitySource.ResolveIdentityAsync(token);
        Open(task, identity);
    }

    /// <inheritdoc/>
    public void Open(AgentTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (_identitySource is not null)
        {
            throw new InvalidOperationException("Open Codex checkpoints asynchronously to verify the account.");
        }
        Open(task, ProviderIdentity.Api(_provider));
    }

    private void Open(AgentTask task, ProviderIdentity identity)
    {
        if (_lease is not null)
        {
            throw new InvalidOperationException("A journal belongs to a single run.");
        }
        Directory.CreateDirectory(_options.Root);
        _lease = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        string fingerprint = Fingerprint(task, identity);
        if (!_options.Resume)
        {
            if (File.Exists(_path))
            {
                throw new IOException("Checkpoint already exists. Use --resume or choose a fresh name.");
            }
            _state = new RunSnapshot(VERSION, fingerprint);
            Save();
            return;
        }

        using (var stream = File.OpenRead(_path))
        {
            CheckSize(stream.Length);
            using var document = JsonDocument.Parse(stream);
            var envelope = document.RootElement;
            if (envelope.ValueKind != JsonValueKind.Object || !envelope.TryGetProperty(STATE, out var saved)
                || !envelope.TryGetProperty(CHECKSUM, out var checksum) || checksum.ValueKind != JsonValueKind.String
                || checksum.GetString() != Digest(saved))
            {
                throw new InvalidDataException("Checkpoint integrity check failed.");
            }
            _state = saved.Deserialize<RunSnapshot>() ?? throw new InvalidDataException("Empty checkpoint.");
        }
        if (_state.Version != VERSION || _state.Fingerprint != fingerprint || _state.Turns.IsDefault
            || _state.Turns.Length > _run.MaxTurns)
        {
            throw new InvalidDataException("Checkpoint version, question, account, model, tools or settings differ.");
        }
        EnsureSettled();
        Console.WriteLine($"Restoring {_state.Turns.Length} saved model turns and their completed tool receipts.");
        if (_options.Report is { } path)
        {
            string? digest = File.Exists(path) ? FileDigest(path) : null;
            if (digest != _state.ReportHash)
            {
                throw new InvalidDataException("The saved report has changed or is missing.");
            }
        }
    }

    /// <inheritdoc/>
    public ModelTurn? Restore(int index)
    {
        EnsureSettled();
        if (index < _state.Turns.Length)
        {
            _position = index;
            _current = _state.Turns[index] ?? throw new InvalidDataException("Missing saved turn.");
            if (_current.Results is null || _current.Searches.IsDefault || _current.Calls.IsDefault
                || _current.Sources.IsDefault
                || _current.Calls.Any(call => call is null) || _current.Results.Any(pair =>
                    pair.Value is null || !_current.Calls.Any(c => c.Id.Value == pair.Key)))
            {
                throw new InvalidDataException("Invalid saved tool receipts.");
            }
            return _current.Restore();
        }
        if (_options.PauseAfter is { } limit && index >= limit)
        {
            throw new ResearchPausedException();
        }
        return null;
    }

    /// <inheritdoc/>
    public void Record(ModelTurn turn)
    {
        ArgumentNullException.ThrowIfNull(turn);
        EnsureSettled();
        _current = new SavedTurn(turn.Id.Value, [.. turn.Calls], turn.Answer, [.. turn.Sources],
            turn.Tokens, [.. turn.SearchStatuses]);
        _position = _state.Turns.Length;
        _state = _state with { Turns = _state.Turns.Add(_current) };
        Save();
    }

    /// <inheritdoc/>
    public ToolExecution? Result(FunctionCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        EnsureSettled();
        Verify(call);
        if (!_current.Results.TryGetValue(call.Id.Value, out var saved))
        {
            return null;
        }
        return saved.Error is { } error
            ? ToolExecution.Failed(call, error) : ToolExecution.FromExternalTool(call, saved.Output);
    }

    /// <inheritdoc/>
    public bool WasDenied(FunctionCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        return _current.Results[call.Id.Value].Denied;
    }

    /// <inheritdoc/>
    public void BeginEffect(FunctionCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        EnsureSettled();
        Verify(call);
        if (_current.Results.ContainsKey(call.Id.Value))
        {
            throw new InvalidOperationException("This operation already has a receipt.");
        }
        _state = _state with { PendingEffect = call.Id.Value };
        Save();
    }

    /// <inheritdoc/>
    public void Record(ToolExecution result, bool denied)
    {
        ArgumentNullException.ThrowIfNull(result);
        var call = result.Call;
        Verify(call);
        if (_state.PendingEffect is { } pending && pending != call.Id.Value)
        {
            throw new InvalidOperationException("A different operation is unresolved.");
        }
        var receipt = new SavedResult(result.Output, result.Error, denied);
        if (_current.Results.TryGetValue(call.Id.Value, out var previous) && previous != receipt)
        {
            throw new InvalidDataException("A completed receipt cannot be changed.");
        }
        if (_options.Report is { } path && call.Name == ToolNames.WRITE_REPORT && result.Error is null)
        {
            _state = _state with { ReportHash = FileDigest(path) };
        }
        _current = _current with { Results = _current.Results.SetItem(call.Id.Value, receipt) };
        _state = _state with { Turns = _state.Turns.SetItem(_position, _current), PendingEffect = null };
        Save();
    }

    /// <inheritdoc/>
    public void Dispose() => _lease?.Dispose();

    private void Verify(FunctionCall call)
    {
        if (!_current.Calls.Contains(call))
        {
            throw new InvalidDataException("Unexpected checkpoint operation.");
        }
    }

    private void EnsureSettled()
    {
        if (_state.PendingEffect is not null)
        {
            throw new InvalidOperationException("An external operation has an unknown outcome. " +
                "Check its effect before starting another run. Automatic retry is disabled.");
        }
    }

    private string Fingerprint(AgentTask task, ProviderIdentity identity)
    {
        // Keep the original API contract byte-for-byte. Legacy Codex fingerprints cannot prove model ownership.
        var contract = new
        {
            task.Question,
            task.Tools,
            _options.Report,
            _options.Clarify,
            identity.Model,
            _provider.ResearchContextTokens,
            _provider.MaxToolResultTokens,
            Limits = _run,
            Servers = _options.McpConfig is { } path ? FileDigest(path) : null,
            External = task.ExternalTools.Values.OrderBy(tool => tool.Name, StringComparer.Ordinal)
        };
        byte[] bytes = _identitySource is null ? JsonSerializer.SerializeToUtf8Bytes(contract)
            : JsonSerializer.SerializeToUtf8Bytes(new { identity.Provider, identity.AccountId, contract });
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private static string FileDigest(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    private static string Digest(JsonElement state) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(state)));

    private static void CheckSize(long length)
    {
        if (length > MAX_BYTES)
        {
            throw new InvalidDataException("Checkpoint size limit exceeded.");
        }
    }

    private void Save()
    {
        string temporary = _path + "." + Path.GetRandomFileName();
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var snapshot = JsonSerializer.SerializeToElement(_state);
                using (var json = new Utf8JsonWriter(stream))
                {
                    json.WriteStartObject();
                    json.WriteString(CHECKSUM, Digest(snapshot));
                    json.WritePropertyName(STATE);
                    snapshot.WriteTo(json);
                    json.WriteEndObject();
                }
                CheckSize(stream.Length);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private const string STATE = "state";
    private const string CHECKSUM = "sha256";
    private const int VERSION = 1;
    private const long MAX_BYTES = 8 * 1024 * 1024;
    private readonly JournalOptions _options;
    private readonly RunOptions _run;
    private readonly OpenAiOptions _provider;
    private readonly IProviderIdentitySource? _identitySource;
    private readonly string _path;
    private FileStream? _lease;
    private RunSnapshot _state = null!;
    private int _position;
    private SavedTurn _current = null!;
}
