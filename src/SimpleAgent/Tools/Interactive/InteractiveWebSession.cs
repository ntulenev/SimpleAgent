using Microsoft.Playwright;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Retains isolated Chromium pages and their action allowances until the task ends.</summary>
internal sealed class InteractiveWebSession : IInteractiveWebSession
{
    internal InteractiveWebSession(WebDocumentReader transport)
    {
        ArgumentNullException.ThrowIfNull(transport);
        _transport = transport;
    }

    /// <inheritdoc/>
    public async Task<WebPageExcerpt> ReadAsync(Uri url, IReadOnlyList<PageAction> actions, string find,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(find);
        await _access.WaitAsync(token);
        try
        {
            return await ReadPageAsync(url, actions, find, token);
        }
        finally
        {
            _access.Release();
        }
    }

    private async Task<WebPageExcerpt> ReadPageAsync(Uri url, IReadOnlyList<PageAction> actions, string find,
        CancellationToken token)
    {
        PublicHttps.Validate(url);
        if (find.Length > 0)
        {
            HtmlPageReader.ValidateFind(find);
        }

        if (actions.Count > PageAction.LIMIT)
        {
            throw new FormatException("Choose at most three actions on a page.");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(_readTimeout);
        try
        {
            Uri requested = new UriBuilder(url) { Fragment = string.Empty }.Uri;
            if (!_pages.TryGetValue(requested, out var page))
            {
                if (_opened.Count >= MAX_PAGES)
                {
                    throw new InvalidDataException("Three interactive pages have already been opened in this task.");
                }

                var main = await _transport.FetchResourceAsync(requested, deadline.Token);
                if (!_pages.TryGetValue(main.Url, out page))
                {
                    if (main.ContentType.Split(MEDIA_PARAMETER_SEPARATOR)[0].Trim().ToLowerInvariant() is not ("text/html" or "application/xhtml+xml"))
                    {
                        throw new InvalidDataException("Interactive reading requires an HTML document.");
                    }

                    var path = main.Url.GetLeftPart(UriPartial.Path);
                    if (!_allowances.TryGetValue(path, out var allowance))
                    {
                        allowance = new PageActionAllowance();
                        _allowances.Add(path, allowance);
                    }

                    allowance.CheckBatch(actions.Count);
                    var browser = await BrowserAsync(deadline.Token);
                    page = await InteractivePage.OpenAsync(browser, _transport, main, allowance, deadline.Token);
                    _opened.Add(page);
                    _pages[main.Url] = page;
                }

                _pages[requested] = page;
            }

            return await page.ReadAsync(actions, find, deadline.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("Interactive page reading timed out.");
        }
        catch (PlaywrightException ex)
        {
            throw new InvalidDataException("Unable to load or read the requested page in Chromium.", ex);
        }
    }

    private async Task<IBrowser> BrowserAsync(CancellationToken token)
    {
        if (_browser is not null)
        {
            return _browser;
        }

        try
        {
            _playwright ??= await Playwright.CreateAsync();
            token.ThrowIfCancellationRequested();
            _browser = await _playwright.Chromium.LaunchAsync(new()
            {
                Headless = true, ChromiumSandbox = true, Timeout = BROWSER_TIMEOUT_MS,
                Args = ["--disable-background-networking", "--force-webrtc-ip-handling-policy=disable_non_proxied_udp",
                    "--proxy-bypass-list=<-loopback>"],
                Proxy = new() { Server = "http://127.0.0.1:9", Bypass = "<-loopback>" }
            });
        }
        catch (PlaywrightException ex)
        {
            throw new InvalidDataException("Interactive browser unavailable. Check the Chromium setup in the README.", ex);
        }

        token.ThrowIfCancellationRequested();
        return _browser;
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        try
        {
            foreach (var page in _opened)
            {
                await page.DisposeAsync();
            }
        }
        finally
        {
            try
            {
                if (_browser is not null)
                {
                    await _browser.DisposeAsync();
                }
            }
            finally
            {
                _playwright?.Dispose();
                _access.Dispose();
            }
        }
    }

    private const char MEDIA_PARAMETER_SEPARATOR = ';';
    private const int MAX_PAGES = 3;
    private const int BROWSER_TIMEOUT_MS = 15_000;
    private static readonly TimeSpan _readTimeout = TimeSpan.FromSeconds(25);
    private readonly SemaphoreSlim _access = new(1, 1);
    private readonly WebDocumentReader _transport;
    private readonly Dictionary<Uri, InteractivePage> _pages = [];
    private readonly List<InteractivePage> _opened = [];
    private readonly Dictionary<string, PageActionAllowance> _allowances = [];
    private IPlaywright? _playwright;
    private IBrowser? _browser;
}
