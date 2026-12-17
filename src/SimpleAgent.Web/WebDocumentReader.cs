using System.Net;
using System.Net.Http.Headers;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Streams public PDF and spreadsheet downloads into the existing bounded attachment readers.</summary>
internal sealed class WebDocumentReader : IWebReader, IBrowserTransport, IDisposable
{
    internal WebDocumentReader(IDownloadDecoder decoder) : this(decoder, ReadResilience.Wrap(new SocketsHttpHandler
    {
        ConnectCallback = PublicHttps.ConnectAsync,
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false
    }))
    { }

    internal WebDocumentReader(IDownloadDecoder decoder, HttpMessageHandler transport)
    {
        ArgumentNullException.ThrowIfNull(decoder);
        ArgumentNullException.ThrowIfNull(transport);
        _decoder = decoder;
        _http = new HttpClient(transport);
    }

    /// <inheritdoc/>
    public IInteractiveWebSession StartSession() => new InteractiveWebSession(this);

    Task<BrowserResource> IBrowserTransport.FetchResourceAsync(Uri url, CancellationToken token, Uri? origin) =>
        DownloadAsync(url, async (final, response, ct) =>
        {
            var content = response.Content;
            using var body = await ReadBodyAsync(content, HtmlPageReader.MAX_BYTES, ct);
            return new BrowserResource(final, content.Headers.ContentType?.ToString() ?? "application/octet-stream",
                body.ToArray(), response.Headers.TryGetValues("Content-Security-Policy", out var policies)
                    ? string.Join(", ", policies) : string.Empty);
        }, token, origin);

    /// <inheritdoc/>
    public Task<WebDocument> ReadAsync(Uri url, CancellationToken token) =>
        DownloadAsync(url, (final, response, ct) => ParseDocumentAsync(url, final, response.Content, ct), token);

    /// <inheritdoc/>
    public Task<WebPageExcerpt> ReadPageAsync(Uri url, string find, CancellationToken token)
    {
        HtmlPageReader.ValidateFind(find);
        return DownloadAsync(url, (final, response, ct) => HtmlPageReader.ReadAsync(final,
            response.Content, find, ct), token);
    }

    /// <inheritdoc/>
    public Task<ArchivedPage> ReadArchivedPageAsync(Uri url, ArchivePeriod period, string find, CancellationToken token)
        => HistoricalPageReader.ReadAsync(_http, url, period, find, _downloadTimeout, token);

    private async Task<T> DownloadAsync<T>(Uri url, Func<Uri, HttpResponseMessage, CancellationToken, Task<T>> read,
        CancellationToken token, Uri? origin = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(_downloadTimeout);
        try
        {
            return await FollowRedirectsAsync(url, read, deadline.Token, origin);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("The document download timed out.");
        }
    }

    private async Task<T> FollowRedirectsAsync<T>(Uri requested,
        Func<Uri, HttpResponseMessage, CancellationToken, Task<T>> read, CancellationToken token, Uri? origin)
    {
        Uri url = requested;
        for (int redirects = 0; redirects <= MAX_REDIRECTS; redirects++)
        {
            PublicHttps.Validate(url);
            if (origin is not null && origin.Authority != url.Authority)
            {
                throw new InvalidDataException("Page resources must stay on the original HTTPS origin.");
            }

            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found
                or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                var location = response.Headers.Location ?? throw new InvalidDataException(
                    "Missing redirect location.");
                url = new UriBuilder(new Uri(url, location)) { Fragment = string.Empty }.Uri;
                continue;
            }

            response.EnsureSuccessStatusCode();
            return await read(url, response, token);
        }

        throw new InvalidDataException("Too many document redirects.");
    }

    private async Task<WebDocument> ParseDocumentAsync(Uri requested, Uri final, HttpContent content,
        CancellationToken token)
    {
        string name = DocumentName(requested, final, content.Headers);
        using var file = await ReadBodyAsync(content, _decoder.Limit(name), token);
        var attachment = await _decoder.DecodeAsync(file, name, token);
        return new WebDocument(final, attachment);
    }

    internal static async Task<MemoryStream> ReadBodyAsync(HttpContent content, int limit, CancellationToken token,
        bool allowEmpty = false)
    {
        if (content.Headers.ContentLength > limit)
        {
            throw TooLarge(limit);
        }
        if (content.Headers.ContentEncoding.Count > 0)
        {
            throw new InvalidDataException("The response uses an unsupported encoding.");
        }

        using var body = await content.ReadAsStreamAsync(token);
        byte[] buffer = new byte[limit + 1];
        int length = await body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, token);
        if (length > limit)
        {
            throw TooLarge(limit);
        }
        if (!allowEmpty && length == 0)
        {
            throw new InvalidDataException("The response is empty.");
        }

        return new MemoryStream(buffer, 0, length, writable: false);
    }

    private static InvalidDataException TooLarge(int limit)
    {
        var error = new InvalidDataException($"The response exceeds the {limit} byte limit.");
        error.Data[typeof(HttpContent)] = limit;
        return error;
    }

    private static string DocumentName(Uri requested, Uri final, HttpContentHeaders headers)
    {
        string name = Path.GetFileName(final.AbsolutePath);
        string? declared = headers.ContentType?.MediaType?.ToLowerInvariant() switch
        {
            "application/pdf" => PDF,
            "text/csv" or "application/csv" => CSV,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" => XLSX,
            null or "application/octet-stream" or "text/plain" => null,
            _ => throw new InvalidDataException("The response is not a PDF, CSV or XLSX document.")
        };
        if (!IsSupported(name))
        {
            var disposition = headers.ContentDisposition;
            string suggested = (disposition?.FileNameStar ?? disposition?.FileName ?? string.Empty).Trim('"');
            string original = Path.GetFileName(requested.AbsolutePath);
            name = new[] { Path.GetFileName(suggested), original }.FirstOrDefault(IsSupported) ?? "document" + declared;
        }

        if (!IsSupported(name) || (declared is not null &&
            !name.EndsWith(declared, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("Expected a PDF, CSV or XLSX document with a matching file type.");
        }

        return name;
    }

    private static bool IsSupported(string name) => Path.GetExtension(name).ToLowerInvariant() is PDF or CSV or XLSX;

    /// <inheritdoc/>
    public void Dispose() => _http.Dispose();

    private const int MAX_REDIRECTS = 4;
    private const string PDF = ".pdf";
    private const string CSV = ".csv";
    private const string XLSX = ".xlsx";
    private static readonly TimeSpan _downloadTimeout = TimeSpan.FromSeconds(20);
    private readonly IDownloadDecoder _decoder;
    private readonly HttpClient _http;
}
