using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Turns;
using SimpleAgent.Tools;
using Xunit;
using static SimpleAgent.Tests.DocumentResponses;
using static SimpleAgent.Tests.PageRequests;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Web")]
public sealed class WebPageTests(ReaderFixture readers) : IClassFixture<ReaderFixture>
{
    [Fact]
    public async Task PageRowPairsHeadersWithValuesAndOmitsHiddenTextAsync()
    {
        const string html = """
            <title>Concert programme</title><p>The Duo</p><h2>Spring concerts</h2>
            <script src="/never.js">The Duo</script><img src="/never.jpg">
            <table><tr><th>Date<th>Act<th>Venue
            <tr hidden><td>Yesterday<td>The Duo<td>Wrong
            <tr><td>24 March<td><span>The&nbsp;Duo</span><td>West <em>Wing</em></table>
            """;
        var http = new DocumentHandler(_ => Body(Encoding.UTF8.GetBytes(html), "text/html"));
        using var reader = new WebDocumentReader(readers.Downloads, http);
        var page = await reader.ReadPageAsync(_pageUrl, "the duo", default);
        Assert.Equal("Spring concerts\nDate = 24 March | Act = The Duo | Venue = West Wing", page.Text);
        Assert.Equal("Concert programme", page.Source.Title);
        Assert.Equal(_pageUrl.AbsoluteUri, page.Source.Url);
        Assert.Single(http.Urls);
    }

    [Fact]
    public async Task PageLinkUsesFinalAddressAndBaseAndFeedsTheRealWorkbookReaderAsync()
    {
        const string html = """
            <title>Spring report</title><base href="../assets/"><h2>Downloads</h2>
            <p>Get the <a href="orders.xlsx?year=2026&amp;month=4">order workbook</a>.</p>
            """;
        var workbook = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "tables", "orders.xlsx"));
        var http = new DocumentHandler(url => url.AbsolutePath switch
        {
            "/start" => Redirect("/2026/reports/index.html"),
            "/2026/reports/index.html" => Body(Encoding.UTF8.GetBytes(html), "text/html"),
            "/2026/assets/orders.xlsx" => Body(workbook, "application/octet-stream"),
            _ => throw new InvalidOperationException()
        });
        using var reader = new WebDocumentReader(readers.Downloads, http);
        const string download = "https://example.org/2026/assets/orders.xlsx?year=2026&month=4";
        var responses = new ScriptedHandler(Complete("a", PageCall("page", "order workbook")),
            Complete("b", Call("open", ToolNames.OPEN_DOCUMENT, JsonSerializer.Serialize(new { url = download }))),
            Complete("c", Call("cell", ToolNames.TABLE_READ, """{"document":"web1","sheet":"Orders","range":"D2"}""")),
            Complete("d", Message("9")));
        using var session = new Session(responses, documents: reader, pages: reader);
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Open " + _pageUrl]), default);
        Assert.Equal(3, http.Urls.Count);
        Assert.Equal(2, result.Sources.Length);
        Assert.Contains("Downloads\norder workbook\nLink: " + download, result.Executions[0].Output);
        Assert.Contains(download, responses.Requests[1].GetProperty("input")[0].GetProperty("output").GetString());
        Assert.Equal("""{"D2":"9"}""", result.Executions[2].Output);
    }

    [Fact]
    public async Task ExcerptKeepsTheMatchedTextAndNeverReturnsPartialLinksAsync()
    {
        string prefix = new('a', 2500);
        string suffix = new('b', 2500);
        string html = $"<p>{prefix} target {suffix}<a href='https://example.org/{prefix}'>long link</a></p>";
        using var reader = new WebDocumentReader(readers.Downloads,
            new DocumentHandler(_ => Body(Encoding.UTF8.GetBytes(html), "text/html")));
        var page = await reader.ReadPageAsync(_pageUrl, "target", default);
        Assert.Contains("target", page.Text);
        Assert.InRange(page.Text.Length, 1, WebPageExcerpt.MAX_CHARACTERS);
        Assert.DoesNotContain("https:", page.Text);
    }

    [Theory]
    [InlineData("<a href='book.xlsx'><img alt='Quarterly report'></a>", "Quarterly report",
        "https://example.org/book.xlsx")]
    [InlineData("<h2>Transport</h2><dl><dt>Timetable</dt><dd>09:45</dd></dl>", "Timetable", "Timetable 09:45")]
    [InlineData("<table><tr><th colspan=2>Zones<tr><td>Green<td>East", "Green", "Green | East")]
    [InlineData("<h2>Downloads</h2><p><a href='book.xlsx'>Workbook</a></p>", ".xlsx", "https://example.org/book.xlsx")]
    [InlineData("<h2>Downloads</h2><p>Seasonal rates</p>", "Downloads", "Seasonal rates")]
    [InlineData("<div>Payment <em>reference</em> number 32</div>", "payment reference", "number 32")]
    [InlineData("<p><b>Capacity</b> 35 people</p>", "Capacity", "Capacity 35 people")]
    [InlineData("<p>Café <span>ouvert</span></p>", "Café", "Café ouvert")]
    public async Task FindsFieldsTextAndDownloadLinksAsync(string html, string find, string expected)
    {
        using var reader = new WebDocumentReader(readers.Downloads, new DocumentHandler(_ =>
        {
            var response = Body(Encoding.Latin1.GetBytes(html), "text/html");
            response.Content.Headers.ContentType!.CharSet = "iso-8859-1";
            return response;
        }));
        Assert.Contains(expected, (await reader.ReadPageAsync(_pageUrl, find, default)).Text);
    }

    [Theory]
    [InlineData("text/html", "<script>secret</script><p aria-hidden=true>secret</p>", "secret")]
    [InlineData("application/octet-stream", "secret", "secret")]
    [InlineData("application/pdf", "secret", "secret")]
    public async Task RejectsMissingStaticEvidenceAndBinaryInputsAsync(string mime, string body, string query)
    {
        using var reader = new WebDocumentReader(readers.Downloads,
            new DocumentHandler(_ => Body(Encoding.UTF8.GetBytes(body), mime)));
        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadPageAsync(_pageUrl, query, default));
    }

    [Fact]
    public async Task RejectsInvalidFindBeforeFetchAndChecksRedirectsAndUnannouncedSizeAsync()
    {
        var http = new DocumentHandler(_ => Redirect("https://127.0.0.1/private"));
        using var reader = new WebDocumentReader(readers.Downloads, http);
        await Assert.ThrowsAsync<FormatException>(() => reader.ReadPageAsync(_pageUrl, "   ", default));
        await Assert.ThrowsAsync<FormatException>(() => reader.ReadPageAsync(_pageUrl, new string('a', 121), default));
        Assert.Empty(http.Urls);
        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadPageAsync(_pageUrl, "label", default));
        Assert.Single(http.Urls);
        var body = new MemoryStream(new byte[512 * 1024 + 1]);
        using var chunked = new WebDocumentReader(readers.Downloads, new DocumentHandler(_ =>
        {
            var content = new StreamContent(new NonSeekable(body));
            content.Headers.ContentType = new MediaTypeHeaderValue("text/html");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() => chunked.ReadPageAsync(_pageUrl, "label", default));
        Assert.False(body.CanRead);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OversizedPageIsFetchedOnlyOncePerRunAsync(bool knownLength)
    {
        var http = new DocumentHandler(_ =>
        {
            var bytes = new byte[HtmlPageReader.MAX_BYTES + 1];
            if (knownLength)
            {
                return Body(bytes, "text/html");
            }
            var content = new StreamContent(new NonSeekable(new MemoryStream(bytes)));
            content.Headers.ContentType = new MediaTypeHeaderValue("text/html");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        using var reader = new WebDocumentReader(readers.Downloads, http);
        Task<ToolExecution> ReadAsync(AttachmentAllowance budget, string suffix, string find) =>
            WebReadFunction.ExecuteAsync(new FunctionCall(new ToolCallId("read"), ToolNames.READ_WEB_PAGE,
                JsonSerializer.Serialize(new
                {
                    url = _pageUrl.AbsoluteUri + suffix,
                    find
                })), budget, reader, null, default);
        var run = new AttachmentAllowance(true);
        Assert.Contains("download limit", (await ReadAsync(run, "#first", "one")).Error);
        Assert.Contains("web search", (await ReadAsync(run, "#second", "two")).Error);
        Assert.Single(http.Urls);
        await ReadAsync(run, "?page=2", "two");
        await ReadAsync(new AttachmentAllowance(true), "", "one");
        Assert.Equal(3, http.Urls.Count);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 3)]
    public async Task WebPermissionAndReadLimitApplyToEveryCallInTheBatchAsync(bool web, int expected)
    {
        var http = new DocumentHandler(_ => Body("<h2>Plan</h2><p>April</p>"u8.ToArray(), "text/html"));
        using var reader = new WebDocumentReader(readers.Downloads, http);
        var calls = Enumerable.Range(1, 4).Select(i => PageCall($"p{i}", "April")).ToArray();
        var responses = new ScriptedHandler(Complete("a", calls), Complete("end", Message("Done.")));
        using var session = new Session(responses, pages: reader);
        var command = web ? Command.Parse(["ask", "Read the page"]) : Command.Parse(["ask",
            "Read the page", "--no-web"]);
        var result = await session.ConsoleSession.RunAsync(command, default);
        Assert.Equal(expected, http.Urls.Count);
        Assert.Equal(expected, result.Executions.Count(execution => execution.Error is null));
        Assert.NotNull(result.Executions[^1].Error);
        bool advertised = responses.Requests[0].GetProperty("tools").EnumerateArray().Any(tool =>
            tool.TryGetProperty("name", out var name) && name.GetString() == ToolNames.READ_WEB_PAGE);
        Assert.Equal(web, advertised);
    }
}
