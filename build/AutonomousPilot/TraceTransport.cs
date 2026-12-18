using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using SimpleAgent.Models.Runs;

namespace AutonomousPilot;

/// <summary>Records synthetic pilot responses or serves an exact sequence with no network fallback.</summary>
internal sealed class TraceTransport : HttpMessageHandler
{
    internal TraceTransport(string store, HttpMessageHandler? sender, bool parallel = false)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _parallel = parallel;
        if (sender is null)
        {
            _expected = JsonSerializer.Deserialize<TraceFrame[]>(File.ReadAllBytes(Path.Combine(store, EXCHANGES)))
                ?? throw new InvalidDataException("Missing trace.");
        }
        else
        {
            _sender = new HttpMessageInvoker(sender);
        }
    }

    internal bool Recording => _sender is not null;
    internal bool RetryEnabled => _expected.FirstOrDefault()?.RetryEnabled == true;

    /// <inheritdoc/>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int slot = Interlocked.Increment(ref _count) - 1;
        var bytes = await request.Content!.ReadAsByteArrayAsync(token);
        string digest = Convert.ToHexString(SHA256.HashData(bytes));
        if (_sender is null)
        {
            var frame = await NextAsync(digest, token);
            if (frame.Status == TraceFrame.TRANSPORT_FAILURE)
            {
                throw new HttpRequestException("Recorded transport failure.");
            }
            var content = new ByteArrayContent(frame.Body);
            content.Headers.ContentType = MediaTypeHeaderValue.Parse(frame.MediaType);
            var replay = new HttpResponseMessage((HttpStatusCode)frame.Status) { Content = content };
            if (frame.DelaySeconds is { } delay)
            {
                replay.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(delay));
            }
            return replay;
        }
        HttpResponseMessage? result = null;
        try
        {
            result = await _sender.SendAsync(request, token);
            byte[] body = result.IsSuccessStatusCode ? await result.Content.ReadAsByteArrayAsync(token) : [];
            var retry = result.Headers.RetryAfter;
            var delay = retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow);
            if (delay is { } pause && pause >= TimeSpan.Zero && pause.TotalSeconds <= int.MaxValue)
            {
                result.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan
                    .FromSeconds(Math.Ceiling(pause.TotalSeconds)));
            }
            string media = result.Content.Headers.ContentType?.ToString() ?? JSON;
            lock (_frames)
            {
                _frames.Add(slot, new TraceFrame(digest, media, body)
                {
                    Status = (int)result.StatusCode,
                    RetryEnabled = true,
                    DelaySeconds = result.Headers.RetryAfter?.Delta?.TotalSeconds is double seconds
                        && seconds <= int.MaxValue ? (int)seconds : null
                });
            }
            return result;
        }
        catch
        {
            result?.Dispose();
            lock (_frames)
            {
                _frames.TryAdd(slot, new TraceFrame(digest, JSON, [])
                {
                    Status = TraceFrame.TRANSPORT_FAILURE,
                    RetryEnabled = true
                });
            }
            throw;
        }
    }

    private async Task<TraceFrame> NextAsync(string digest, CancellationToken token)
    {
        // A faster replay branch can reach its next request before the other branch has started.
        // Wait for that branch to consume the intervening frames. Never skip or reorder a frame.
        while (true)
        {
            Task advance;
            lock (_frames)
            {
                if (!_mismatch && _next < _expected.Length && _expected[_next].Fingerprint == digest)
                {
                    var frame = _expected[_next++];
                    _advanced.TrySetResult();
                    _advanced = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    return frame;
                }
                if (_mismatch || !_parallel || !_expected.Skip(_next).Any(frame => frame.Fingerprint == digest))
                {
                    throw Divergence();
                }
                advance = _advanced.Task;
            }
            try
            {
                await advance.WaitAsync(_branchTimeout, token);
            }
            catch (TimeoutException)
            {
                lock (_frames)
                {
                    throw Divergence();
                }
            }
        }
    }

    private InvalidDataException Divergence()
    {
        _mismatch = true;
        _advanced.TrySetResult();
        return new InvalidDataException($"Replay diverged at request {_next + 1}.");
    }

    private bool CanRescore(bool verifiedReread, byte[] current)
    {
        using var previous = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(_store, STATE)));
        var root = previous.RootElement;
        if (!root.TryGetProperty(REASON, out var reason))
        {
            return false;
        }
        if (_next < _expected.Length && root.TryGetProperty(ANSWER, out var saved)
            && saved.ValueKind == JsonValueKind.String && root.TryGetProperty(TOOLS, out var tools)
            && tools.ValueKind == JsonValueKind.Array)
        {
            // A locally normalized answer may omit a redundant formatting turn.
            using var now = JsonDocument.Parse(current);
            var result = now.RootElement;
            return result.TryGetProperty(ANSWER, out var value) && saved.GetString() == value.GetString()
                && result.TryGetProperty(TOOLS, out var executed) && JsonElement.DeepEquals(tools, executed);
        }
        return reason.GetString() is EvidenceRejection.SOURCE_LINES or EvidenceRejection.RESULT_FIELD
            || verifiedReread && reason.ValueKind == JsonValueKind.Null
                && root.TryGetProperty(FAILURE, out var failure) && failure.GetString() == nameof(InvalidDataException)
                && root.TryGetProperty(ANSWER, out var answer) && answer.ValueKind == JsonValueKind.Null;
    }

    internal void Complete(string output, object observations, bool verifiedCorrection = false,
        bool verifiedReread = false)
    {
        byte[] current = JsonSerializer.SerializeToUtf8Bytes(observations);
        bool recovered = _sender is null && verifiedCorrection && CanRescore(verifiedReread, current);
        if (_sender is null)
        {
            if (_mismatch || _next != _count || _next == 0 || !recovered && _next != _expected.Length)
            {
                throw new InvalidDataException("Replay request mismatch or unused responses.");
            }
        }
        else
        {
            if (_count != _frames.Count)
            {
                throw new InvalidDataException("Interrupted transport. Recording is incomplete.");
            }
            Save(Path.Combine(output, EXCHANGES), JsonSerializer.SerializeToUtf8Bytes(_frames.Values));
        }
        Save(Path.Combine(output, STATE), current);
        if (_sender is null && !recovered && !File.ReadAllBytes(Path.Combine(_store, STATE)).SequenceEqual(current))
        {
            throw new InvalidDataException("Replay changed the observed tools, validation decision or saved state.");
        }
    }

    private static void Save(string path, byte[] bytes)
    {
        using var file = File.Open(path, FileMode.CreateNew);
        file.Write(bytes);
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _sender?.Dispose();
        }
        base.Dispose(disposing);
    }

    private const string FAILURE = "failure";
    private const string TOOLS = "tools";
    private const string ANSWER = "answer";
    private const string REASON = "reason";
    private const string EXCHANGES = "responses.json";
    private const string STATE = "observations.json";
    private const string JSON = "application/json";
    private readonly string _store;
    private readonly HttpMessageInvoker? _sender;
    private readonly TraceFrame[] _expected = [];
    private readonly SortedDictionary<int, TraceFrame> _frames = [];
    private static readonly TimeSpan _branchTimeout = TimeSpan.FromSeconds(5);
    private readonly bool _parallel;
    private TaskCompletionSource _advanced = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _next;
    private volatile bool _mismatch;
    private int _count;
}
