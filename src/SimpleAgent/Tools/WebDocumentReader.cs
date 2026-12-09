using System.Net;
using System.Net.Http.Headers;
using SimpleAgent.Abstractions;
using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Streams public PDF and spreadsheet downloads into the existing bounded attachment readers.</summary>
internal sealed class WebDocumentReader : IWebDocumentReader, IDisposable
{
    internal WebDocumentReader() : this(new SocketsHttpHandler
    {
        ConnectCallback = PublicHttps.ConnectAsync, AllowAutoRedirect = false, UseCookies = false, UseProxy = false
    }) { }

    internal WebDocumentReader(HttpMessageHandler transport) => _http = new HttpClient(transport);

    /// <inheritdoc/>
    public async Task<WebDocument> ReadAsync(Uri url, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(DownloadTimeout);
        try
        {
            return await DownloadAsync(url, deadline.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("The document download timed out.");
        }
    }

    private async Task<WebDocument> DownloadAsync(Uri requested, CancellationToken token)
    {
        Uri url = requested;
        for (int redirects = 0; redirects <= MAX_REDIRECTS; redirects++)
        {
            PublicHttps.Validate(url);
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                var location = response.Headers.Location ?? throw new InvalidDataException("Missing redirect location.");
                url = new UriBuilder(new Uri(url, location)) { Fragment = string.Empty }.Uri;
                continue;
            }

            response.EnsureSuccessStatusCode();
            var content = response.Content;
            string name = DocumentName(requested, url, content.Headers);
            string extension = Path.GetExtension(name).ToLowerInvariant();
            int limit = extension == PDF ? PdfReader.MAX_BYTES : SpreadsheetReader.MAX_BYTES;
            if (content.Headers.ContentLength > limit || content.Headers.ContentEncoding.Count > 0)
            {
                throw new InvalidDataException("The document exceeds its byte limit or uses an unsupported encoding.");
            }

            using var body = await content.ReadAsStreamAsync(token);
            byte[] buffer = new byte[limit + 1];
            int length = await body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, token);
            if (length == 0 || length > limit)
            {
                throw new InvalidDataException($"Choose a nonempty {extension} document up to {limit:N0} bytes.");
            }

            using var file = new MemoryStream(buffer, 0, length, writable: false);
            var attachment = extension == PDF ? await PdfReader.LoadAsync(file, name, token) :
                await SpreadsheetReader.LoadAsync(file, name, extension == CSV, token);
            return new WebDocument(url, attachment);
        }

        throw new InvalidDataException("Too many document redirects.");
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
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(20);
    private readonly HttpClient _http;
}
