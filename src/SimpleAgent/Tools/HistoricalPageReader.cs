using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using SimpleAgent.Models.Documents;

namespace SimpleAgent.Tools;

/// <summary>Looks up exact public page captures and verifies the replay timestamp before extracting evidence.</summary>
internal static class HistoricalPageReader
{
    internal static async Task<ArchivedPage> ReadAsync(HttpClient http, Uri original, ArchivePeriod period,
        string find, TimeSpan timeout, CancellationToken token)
    {
        PublicHttps.Validate(original);
        ArgumentNullException.ThrowIfNull(period);
        HtmlPageReader.ValidateFind(find);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        List<string> failures = [];
        foreach (var service in _services)
        {
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
            attempt.CancelAfter(_serviceTimeout);
            try
            {
                var capture = await FindAsync(http, service, original, period, attempt.Token);
                if (capture is null)
                {
                    failures.Add($"{service.Index.Host}: no matching capture");
                    continue;
                }

                return await ReplayAsync(http, capture, original, find, attempt.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                if (deadline.IsCancellationRequested)
                {
                    throw new TimeoutException("Historical page lookup exceeded the download deadline.");
                }

                failures.Add($"{service.Index.Host}: timed out");
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or JsonException)
            {
                failures.Add($"{service.Index.Host}: {ex.Message}");
            }
        }

        token.ThrowIfCancellationRequested();
        throw new InvalidDataException("Archived evidence unavailable. " + string.Join(" · ", failures));
    }

    private static async Task<Capture?> FindAsync(HttpClient http, ArchiveService service, Uri original,
        ArchivePeriod period, CancellationToken token)
    {
        string dates = FormattableString.Invariant($"&from={period.From:yyyyMMdd}000000&to={period.To:yyyyMMdd}235959");
        string query = $"?url={Uri.EscapeDataString(original.AbsoluteUri)}{dates}&matchType=exact&output=json" +
            $"&limit={MAX_INDEX_ROWS}&{service.Fields}";
        using var response = await http.GetAsync(new Uri(service.Index, query),
            HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        using var index = await WebDocumentReader.ReadBodyAsync(response.Content, INDEX_BYTES, token, allowEmpty: true);
        if (index.Length == 0)
        {
            return null;
        }

        var rows = service.LineDelimited ? ReadLines(index) : ReadTable(index);
        foreach (var row in rows.Take(MAX_INDEX_ROWS))
        {
            if (row.Status != "200" || row.Mime is not ("text/html" or "application/xhtml+xml") ||
                !Uri.TryCreate(row.Url, UriKind.Absolute, out var indexed) || indexed != original ||
                indexed.UserInfo.Length != 0 || indexed.Fragment.Length != 0 ||
                !DateTimeOffset.TryParseExact(row.Stamp, STAMP_FORMAT, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var instant) ||
                !period.Contains(instant))
            {
                continue;
            }

            return new(new Uri(service.Replay, $"{row.Stamp}id_/{original.AbsoluteUri}"), instant);
        }

        return null;
    }

    private static async Task<ArchivedPage> ReplayAsync(HttpClient http, Capture capture, Uri original, string find,
        CancellationToken token)
    {
        using var response = await http.GetAsync(capture.Replay, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.OK ||
            !response.Headers.TryGetValues("Memento-Datetime", out var headers) ||
            !DateTimeOffset.TryParseExact(string.Join(",", headers), "r", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var actual) ||
            actual != capture.Instant)
        {
            throw new InvalidDataException("The replay did not confirm the indexed capture time.");
        }

        var page = await HtmlPageReader.ReadAsync(capture.Replay, response.Content, find, token, includeLinks: false);
        return new ArchivedPage(original, actual, page);
    }

    private static IEnumerable<IndexRow> ReadLines(Stream body)
    {
        using var reader = new StreamReader(body, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            using var json = JsonDocument.Parse(line);
            var row = json.RootElement;
            if (row.ValueKind == JsonValueKind.Object)
            {
                yield return new(Field(row, "timestamp"), Field(row, "url"), Field(row, "status"), Field(row, "mime"));
            }
        }
    }

    private static string? Field(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static IEnumerable<IndexRow> ReadTable(Stream body)
    {
        using var json = JsonDocument.Parse(body);
        var table = json.RootElement;
        if (table.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Expected a Wayback CDX table.");
        }

        if (table.GetArrayLength() == 0)
        {
            yield break;
        }

        var header = table[0];
        if (header.ValueKind != JsonValueKind.Array || !header.EnumerateArray()
            .Select(field => field.ValueKind == JsonValueKind.String ? field.GetString() : null).SequenceEqual(_columns))
        {
            throw new InvalidDataException("Unexpected Wayback CDX column order.");
        }

        foreach (var row in table.EnumerateArray().Skip(1))
        {
            if (row.ValueKind == JsonValueKind.Array && row.GetArrayLength() == _columns.Length &&
                row.EnumerateArray().All(field => field.ValueKind == JsonValueKind.String))
            {
                yield return new(row[STAMP_COLUMN].GetString(), row[URL_COLUMN].GetString(),
                    row[STATUS_COLUMN].GetString(), row[MIME_COLUMN].GetString());
            }
        }
    }

    /// <summary>A trusted archive index and its raw HTML replay endpoint.</summary>
    /// <param name="Index">The CDX endpoint.</param>
    /// <param name="Replay">The replay URL prefix.</param>
    /// <param name="Fields">The provider-specific CDX parameters.</param>
    /// <param name="LineDelimited">Whether CDX emits one JSON object per line.</param>
    private sealed record ArchiveService(Uri Index, Uri Replay, string Fields, bool LineDelimited);

    /// <summary>Identifies one capture selected from the archive index.</summary>
    /// <param name="Replay">The exact replay address.</param>
    /// <param name="Instant">The indexed capture instant.</param>
    private sealed record Capture(Uri Replay, DateTimeOffset Instant);

    /// <summary>Represents one provider row before its URL, date and metadata have been checked.</summary>
    /// <param name="Stamp">The UTC capture timestamp.</param>
    /// <param name="Url">The indexed original address.</param>
    /// <param name="Status">The archived response status.</param>
    /// <param name="Mime">The archived content type.</param>
    private sealed record IndexRow(string? Stamp, string? Url, string? Status, string? Mime);

    private const int STAMP_COLUMN = 0;
    private const int URL_COLUMN = 1;
    private const int STATUS_COLUMN = 2;
    private const int MIME_COLUMN = 3;
    private const int INDEX_BYTES = 32 * 1024;
    private const int MAX_INDEX_ROWS = 8;
    private const string STAMP_FORMAT = "yyyyMMddHHmmss";
    private static readonly TimeSpan _serviceTimeout = TimeSpan.FromSeconds(15);
    private static readonly string[] _columns = ["timestamp", "original", "statuscode", "mimetype"];
    private static readonly ArchiveService[] _services =
    [
        new(new("https://arquivo.pt/wayback/cdx"), new("https://arquivo.pt/noFrame/replay/"), "filter=status:200", true),
        new(new("https://web.archive.org/cdx/search/cdx"), new("https://web.archive.org/web/"),
            "filter=statuscode:200&fl=" + string.Join(",", _columns), false)
    ];
}
