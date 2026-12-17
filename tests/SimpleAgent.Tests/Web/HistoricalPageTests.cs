using System.Net;
using System.Text;
using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Tools;
using Xunit;
using static SimpleAgent.Tests.DocumentResponses;
using static SimpleAgent.Tests.PageRequests;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Web")]
public sealed class HistoricalPageTests(ReaderFixture readers) : IClassFixture<ReaderFixture>
{
    [Theory]
    [InlineData("20210114235959", "Thu, 14 Jan 2021 23:59:59 GMT")]
    [InlineData("20210101000000", "Fri, 01 Jan 2021 00:00:00 GMT")]
    public async Task ArchivedReadsCheckBothUtcBoundariesAndReturnTheOriginalPriceRowAsync(string stamp, string header)
    {
        const string page = "https://museum.example/visit?lang=en&area=main";
        string index = JsonSerializer.Serialize(new
        {
            timestamp = stamp,
            url = page,
            status = "200",
            mime = "text/html"
        });
        var http = new DocumentHandler(url =>
        {
            if (url.AbsolutePath == "/wayback/cdx")
            {
                Assert.Contains("from=20210101000000&to=20210114235959", url.Query);
                Assert.Contains(Uri.EscapeDataString(page), url.Query);
                return ArchiveIndex(index);
            }

            Assert.Equal($"https://arquivo.pt/noFrame/replay/{stamp}id_/{page}", url.AbsoluteUri);
            return ArchiveReplay("<p>$18<br>Adults</p>", header);
        });
        using var reader = new WebDocumentReader(readers.Downloads, http);
        var capture = await reader.ReadArchivedPageAsync(new(page), ArchivePeriod.Parse("2021-01-01", "2021-01-14"),
            "Adults", default);
        Assert.Equal(page, capture.Original.AbsoluteUri);
        Assert.Equal(DateTimeOffset.Parse(header), capture.Captured);
        Assert.Contains("$18 Adults", capture.Page.Text);
        Assert.Equal(http.Urls.Last().AbsoluteUri, capture.Page.Source.Url);
        Assert.Equal(2, http.Urls.Count);
    }

    [Fact]
    public async Task WaybackFallbackSkipsUnrelatedCapturesAndCitesTheConfirmedReplayAsync()
    {
        const string original = "https://museum.example/staff";
        const string index = """
            [["timestamp","original","statuscode","mimetype"],
             ["20210201000000","https://museum.example/staff","200","text/html"],
             ["20210107000000","https://museum.example/other","200","text/html"],
             ["20210107000000","https://museum.example/staff","302","text/html"],
             ["20210107000000","https://museum.example/staff","200","text/html"]]
            """;
        var http = new DocumentHandler(url => url.Host == "arquivo.pt"
            ? new(HttpStatusCode.ServiceUnavailable) : url.AbsolutePath.StartsWith("/cdx/", StringComparison.Ordinal)
                ? ArchiveIndex(index) : ArchiveReplay("<p>Director: Jo Lee</p>", "Thu, 07 Jan 2021 00:00:00 GMT"));
        using var reader = new WebDocumentReader(readers.Downloads, http);
        var capture = await reader.ReadArchivedPageAsync(new(original), ArchivePeriod.Parse("2021-01-01", "2021-01-31"),
            "Director", default);
        Assert.Equal(3, http.Urls.Count);
        Assert.Contains("/web/20210107000000id_/", capture.Page.Source.Url);
        Assert.Equal("Director: Jo Lee", capture.Page.Text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Fri, 08 Jan 2021 00:00:00 GMT")]
    public async Task MissingOrShiftedReplayDateCannotBecomeHistoricalEvidenceAsync(string? replayDate)
    {
        const string row = """
            {"timestamp":"20210107000000","url":"https://museum.example/visit","status":"200","mime":"text/html"}
            """;
        var http = new DocumentHandler(url => url.Host == "web.archive.org" ? ArchiveIndex("[]")
            : url.AbsolutePath == "/wayback/cdx" ? ArchiveIndex(row) : ArchiveReplay("<p>Adults $99</p>", replayDate));
        using var reader = new WebDocumentReader(readers.Downloads, http);
        var failure = await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadArchivedPageAsync(
            new("https://museum.example/visit"), ArchivePeriod.Parse("2021-01-07", "2021-01-07"), "Adults", default));
        Assert.Contains("did not confirm", failure.Message);
        Assert.DoesNotContain("99", failure.Message);
        Assert.DoesNotContain(http.Urls, url => url.Host == "museum.example");
    }

    [Theory]
    [InlineData("2021-02-29", "2021-03-01")]
    [InlineData("2021-03-01", "2021-02-01")]
    [InlineData("01/02/2021", "2021-03-01")]
    public void InvalidArchivePeriodsAreRejected(string from, string to) =>
        Assert.Throws<FormatException>(() => ArchivePeriod.Parse(from, to));

    [Theory]
    [InlineData(true, 4)]
    [InlineData(false, 0)]
    public async Task HistoricalAndStaticReadsShareThePageBudgetAndWebPermissionAsync(bool web, int requests)
    {
        const string args = """
            {"url":"https://museum.example/visit","from":"2021-01-01","to":"2021-01-14","find":"Adults"}
            """;
        const string row = """
            {"timestamp":"20210107000000","url":"https://museum.example/visit","status":"200","mime":"text/html"}
            """;
        var http = new DocumentHandler(url => url.AbsolutePath == "/wayback/cdx" ? ArchiveIndex(row)
            : ArchiveReplay("<p>April</p><p>Adults $20</p>", "Thu, 07 Jan 2021 00:00:00 GMT"));
        using var reader = new WebDocumentReader(readers.Downloads, http);
        var responses = new ScriptedHandler(Complete("a", PageCall("one", "April"), PageCall("two", "April"),
            Call("three", ToolNames.READ_ARCHIVED_PAGE, args), Call("four", ToolNames.READ_ARCHIVED_PAGE, args)),
            Complete("b", Message("Done")));
        using var session = new Session(responses, pages: reader);
        var run = await session.ConsoleSession.RunAsync(Command.Parse(web ? ["ask", "Read"] :
            ["ask", "Read", "--no-web"]), default);
        Assert.Equal(requests, http.Urls.Count);
        Assert.NotNull(run.Executions.Last().Error);
        Assert.Equal(web, run.Executions[2].Capture is not null);
        Assert.Equal(web, responses.Requests[0].GetProperty("tools").EnumerateArray().Any(tool =>
            tool.TryGetProperty("name", out var name) && name.GetString() == ToolNames.READ_ARCHIVED_PAGE));
        if (web)
        {
            Assert.Contains($"all {AttachmentAllowance.MAX_PAGE_READS} live or archived page reads",
                run.Executions.Last().Error);
            Assert.Contains("Snapshot  2021-01-07", session.Output.ToString());
            Assert.Contains("Adults $20", run.Executions[2].Output);
            Assert.Single(run.Sources.Where(source => source.Url.Contains("id_/", StringComparison.Ordinal)));
        }
    }

    private static HttpResponseMessage ArchiveIndex(string json) => Body(Encoding.UTF8.GetBytes(json),
        "application/json");

    private static HttpResponseMessage ArchiveReplay(string html, string? date)
    {
        var response = Body(Encoding.UTF8.GetBytes(html), "text/html");
        if (date is not null)
        {
            response.Headers.TryAddWithoutValidation("Memento-Datetime", date);
        }

        return response;
    }
}
