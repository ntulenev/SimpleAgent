using Microsoft.Playwright;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Turns;

namespace SimpleAgent.Tools;

/// <summary>Operates named controls on one document and brokers its read-only network requests.</summary>
internal sealed class InteractivePage : IAsyncDisposable
{
    private InteractivePage(IBrowserContext context, IPage page, IBrowserTransport transport, BrowserResource main,
        PageActionAllowance allowance)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(main);
        ArgumentNullException.ThrowIfNull(allowance);
        _context = context;
        _page = page;
        _transport = transport;
        _main = main;
        _allowance = allowance;
    }

    internal static async Task<InteractivePage> OpenAsync(IBrowser browser, IBrowserTransport transport,
        BrowserResource main, PageActionAllowance allowance, CancellationToken token)
    {
        var context = await browser.NewContextAsync(new()
        {
            Offline = true,
            AcceptDownloads = false,
            ServiceWorkers = ServiceWorkerPolicy.Block
        });
        InteractivePage? reader = null;
        try
        {
            var page = await context.NewPageAsync();
            reader = new InteractivePage(context, page, transport, main, allowance);
            await context.RouteWebSocketAsync("**/*", socket => socket.CloseAsync());
            await context.RouteAsync("**/*", reader.RouteAsync);
            await page.GotoAsync(main.Url.AbsoluteUri, new()
            {
                WaitUntil = WaitUntilState.DOMContentLoaded,
                Timeout = NAVIGATION_TIMEOUT_MS
            }).WaitAsync(token);
            return reader;
        }
        catch (Exception failure)
        {
            await CloseAfterFailureAsync(failure, () =>
                reader is null ? context.CloseAsync() : reader.DisposeAsync().AsTask());
            throw;
        }
    }

    internal async Task<WebPageExcerpt> ReadAsync(IReadOnlyList<PageAction> actions,
        string find, CancellationToken token)
    {
        _allowance.CheckBatch(actions.Count);
        string[] before = actions.Count == 0 ? [] : await SnapshotAsync(find, token);
        List<string> lines = [];
        bool actionFailed = false;
        foreach (var action in actions)
        {
            token.ThrowIfCancellationRequested();
            _allowance.StartAction();
            try
            {
                if (action.Kind == PageAction.SELECT)
                {
                    var select = _page.GetByRole(AriaRole.Combobox, new() { Name = action.Label, Exact = true });
                    await select.SelectOptionAsync(new SelectOptionValue { Label = action.Value },
                        new() { Timeout = ACTION_TIMEOUT_MS }).WaitAsync(token);
                    lines.Add($"Selected · {action.Label} = {action.Value}");
                }
                else
                {
                    var options = new PageGetByRoleOptions { Name = action.Label, Exact = true };
                    var button = _page.GetByRole(AriaRole.Button, options).Or(_page.GetByRole(AriaRole.Tab, options));
                    await button.ClickAsync(new() { Timeout = ACTION_TIMEOUT_MS }).WaitAsync(token);
                    lines.Add($"Clicked · {action.Label}");
                }
            }
            catch (Exception ex) when (ex is PlaywrightException or TimeoutException)
            {
                actionFailed = true;
                lines.Add($"Action failed · {action.Label}. Check the visible labels and options.");
                break;
            }
        }

        await WaitForUpdatesAsync(token);

        string[] evidence = await SnapshotAsync(find, token);
        if (actions.Count > 0 && !actionFailed)
        {
            long started = Environment.TickCount64;
            while (before.SequenceEqual(evidence) && Environment.TickCount64 - started < SETTLE_TIMEOUT_MS)
            {
                await Task.Delay(POLL_MS, token);
                evidence = await SnapshotAsync(find, token);
            }
        }

        lines.Insert(0, $"Page actions · {_allowance.Used}/{PageAction.LIMIT} used");
        foreach (string line in evidence)
        {
            if (lines.Sum(s => s.Length + 1) + line.Length >= WebPageExcerpt.MAX_CHARACTERS)
            {
                break;
            }

            lines.Add(line);
        }

        string title = await _page.EvaluateAsync<string>("limit => document.title.slice(0, limit)",
            MAX_TITLE).WaitAsync(token);
        return new WebPageExcerpt(new SourceCitation(string.IsNullOrWhiteSpace(title) ? _main.Url.Host : title,
            _main.Url.AbsoluteUri), string.Join(Environment.NewLine, lines));
    }

    private Task<string[]> SnapshotAsync(string find, CancellationToken token) =>
        _page.EvaluateAsync<string[]>(_evidenceScript.Value, find).WaitAsync(token);

    private async Task WaitForUpdatesAsync(CancellationToken token)
    {
        long started = Environment.TickCount64;
        Interlocked.Exchange(ref _lastNetworkChange, started);
        while (Environment.TickCount64 - started < SETTLE_TIMEOUT_MS)
        {
            await Task.Delay(POLL_MS, token);
            if (Volatile.Read(ref _activeRequests) == 0 &&
                Environment.TickCount64 - Interlocked.Read(ref _lastNetworkChange) >= QUIET_INTERVAL_MS)
            {
                return;
            }
        }
    }

    private async Task RouteAsync(IRoute route)
    {
        Interlocked.Increment(ref _activeRequests);
        var request = route.Request;
        try
        {
            if (request.Method != "GET" || !Uri.TryCreate(request.Url, UriKind.Absolute, out var url)
                || url.Scheme != Uri.UriSchemeHttps || url.Authority != _main.Url.Authority
                || request.Frame != _page.MainFrame || Interlocked.Increment(ref _requests) > MAX_REQUESTS)
            {
                await route.AbortAsync();
                return;
            }

            BrowserResource body;
            if (request.IsNavigationRequest)
            {
                if (_mainServed || url != _main.Url)
                {
                    await route.AbortAsync();
                    return;
                }

                _mainServed = true;
                body = _main;
            }
            else if (request.ResourceType is "script" or "stylesheet" or "xhr" or "fetch")
            {
                body = await _transport.FetchResourceAsync(url, _lifetime.Token, _main.Url);
            }
            else
            {
                await route.AbortAsync();
                return;
            }

            if (Interlocked.Add(ref _bytes, body.Bytes.Length) > MAX_BYTES)
            {
                await route.AbortAsync();
                return;
            }

            string policy = body.ContentPolicy.Length == 0 ? POLICY : body.ContentPolicy + ", " + POLICY;
            await route.FulfillAsync(new()
            {
                BodyBytes = body.Bytes,
                ContentType = body.ContentType,
                Headers = new Dictionary<string, string> { ["Content-Security-Policy"] = policy }
            });
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or TimeoutException
            or PlaywrightException or OperationCanceledException)
        {
            try
            {
                await route.AbortAsync();
            }
            catch (PlaywrightException)
            {
                // The page closed while the request was in flight.
            }
        }
        finally
        {
            Interlocked.Exchange(ref _lastNetworkChange, Environment.TickCount64);
            Interlocked.Decrement(ref _activeRequests);
        }
    }

    private static string LoadEvidenceScript()
    {
        using var stream = typeof(InteractivePage).Assembly.GetManifestResourceStream(
            "SimpleAgent.Tools.Interactive.page-evidence.js") ?? throw new InvalidOperationException(
                "Missing page reader.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => CloseAsync(_lifetime, () => _context.CloseAsync());

    internal static async ValueTask CloseAsync(CancellationTokenSource lifetime, Func<Task> closeContext)
    {
        using (lifetime)
        {
            try
            {
                await lifetime.CancelAsync();
            }
            catch (Exception failure)
            {
                await CloseAfterFailureAsync(failure, closeContext);
                throw;
            }

            await closeContext();
        }
    }

    private static async Task CloseAfterFailureAsync(Exception failure, Func<Task> close)
    {
        try
        {
            await close();
        }
        catch (Exception cleanup)
        {
            failure.Data[CLEANUP_ERROR] = cleanup;
        }
    }

    private const string CLEANUP_ERROR = "InteractivePage.CleanupError";
    private const float NAVIGATION_TIMEOUT_MS = 12_000;
    private const float ACTION_TIMEOUT_MS = 2500;
    private const int SETTLE_TIMEOUT_MS = 3000;
    private const int QUIET_INTERVAL_MS = 300;
    private const int POLL_MS = 50;
    private const int MAX_REQUESTS = 24;
    private const int MAX_TITLE = 128;
    private const int MAX_BYTES = 2 * 1024 * 1024;
    private const string POLICY =
        "default-src 'none'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; " +
        "connect-src 'self'; base-uri 'self'; form-action 'none'; frame-src 'none'; worker-src 'none'; " +
        "sandbox allow-scripts allow-same-origin";
    private static readonly Lazy<string> _evidenceScript = new(LoadEvidenceScript);
    private readonly IBrowserContext _context;
    private readonly IPage _page;
    private readonly IBrowserTransport _transport;
    private readonly BrowserResource _main;
    private readonly CancellationTokenSource _lifetime = new();
    private bool _mainServed;
    private readonly PageActionAllowance _allowance;
    private int _requests;
    private int _activeRequests;
    private long _lastNetworkChange;
    private int _bytes;
}
