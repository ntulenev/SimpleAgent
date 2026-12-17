using System.Net;
using System.Text;
using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Tools;
using SimpleAgent.Tools;
using Xunit;
using static SimpleAgent.Tests.DocumentResponses;
using static SimpleAgent.Tests.PageRequests;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Web")]
public sealed class InteractivePageTests(ReaderFixture readers) : IClassFixture<ReaderFixture>
{
    [Fact]
    public async Task InteractiveTimetableRetainsSelectionsAndCountsFailedAttemptsAcrossCallsAsync()
    {
        var site = new InteractiveFixtureSite(Path.Combine(AppContext.BaseDirectory, "interactive-site"));
        using var reader = new WebDocumentReader(readers.Downloads, site);
        var url = new Uri("https://north-quay.example.org/departures.html");
        await using var browser = reader.StartSession();
        var overview = await browser.ReadAsync(url, [], "York", default);
        Assert.Contains("Select Day", overview.Text);
        Assert.DoesNotContain("22:36", overview.Text);
        var selected = await browser.ReadAsync(url, [new PageAction("select", "Day", "Sunday")], "York", default);
        Assert.Contains("18:42 | York | 1", selected.Text);
        Assert.Contains("22:36 | York | 4", selected.Text);
        Assert.DoesNotContain("23:06", selected.Text);
        var again = await browser.ReadAsync(new Uri(url, "#board"), [], "York", default);
        Assert.Contains("1/3 used", again.Text);
        Assert.Contains("22:36", again.Text);
        var missing = await browser.ReadAsync(url, [new PageAction("click", "Missing", "")], "", default);
        Assert.Contains("Action failed", missing.Text);
        var third = await browser.ReadAsync(url, [new PageAction("select", "Day", "Saturday")], "York", default);
        Assert.Contains("3/3 used", third.Text);
        Assert.Contains("23:06 | York", third.Text);
        await Assert.ThrowsAsync<InvalidDataException>(() => browser.ReadAsync(url,
            [new PageAction("select", "Day", "Sunday")], "", default));
        Assert.Single(site.Visits, v => v == "/departures.html");
        await Assert.ThrowsAsync<InvalidDataException>(() => browser.ReadAsync(new Uri(url, "?view=compact"),
            [new PageAction("select", "Day", "Sunday")], "", default));
    }

    [Fact]
    public async Task InteractiveWorkbookLinkFeedsTheExistingXlsxReaderAsync()
    {
        using var reader = new WebDocumentReader(readers.Downloads,
            new InteractiveFixtureSite(Path.Combine(AppContext.BaseDirectory,
            "interactive-site")));
        await using var browser = reader.StartSession();
        var url = new Uri("https://north-quay.example.org/reports.html");
        var selected = await browser.ReadAsync(url, [new PageAction("select", "Year", "2024")], "workbook", default);
        var link = selected.Text.Split('\n').Single(s => s.StartsWith("Link ·", StringComparison.Ordinal))
            .Split(" · ")[^1].Trim();
        Assert.Equal("https://north-quay.example.org/annual-r7.xlsx", link);
        Assert.Equal(url.AbsoluteUri, selected.Source.Url);
        var workbook = await reader.ReadAsync(new Uri(link), default);
        var sheet = Assert.Single(workbook.File.Sheets);
        Assert.Equal("Annual sales", sheet.Name);
        Assert.Equal("Central", sheet.At(2, 1));
        Assert.Equal("478250", sheet.At(2, 2));
    }

    [Fact]
    public async Task InteractiveTabFiltersHiddenEvidenceAndBlocksPrivateResourcesAndPostAsync()
    {
        const string html = """
            <title>Journey</title><button role="tab" onclick="showPanel()">Details</button>
            <p hidden id="detail">Garden platform</p>
            <script>function showPanel(){
            """ + """
            setTimeout(()=>detail.hidden=false, 650); fetch('/mutate',{method:'POST'}).catch(()=>{});
                fetch('https://127.0.0.1/private').catch(()=>{});}</script>
            """;
        var http = new DocumentHandler(_ => Body(Encoding.UTF8.GetBytes(html), "text/html"));
        using var reader = new WebDocumentReader(readers.Downloads, http);
        await using var session = reader.StartSession();
        var first = await session.ReadAsync(_pageUrl, [], "Garden", default);
        Assert.DoesNotContain("Garden platform", first.Text);
        var after = await session.ReadAsync(_pageUrl, [new PageAction("click", "Details", "")], "Garden", default);
        Assert.Contains("Clicked · Details", after.Text);
        Assert.Contains("Garden platform", after.Text);
        Assert.Single(http.Urls);
    }

    [Fact]
    public async Task InteractiveReaderHonorsSourcePolicyAndRejectsCrossOriginAssetRedirectsAsync()
    {
        var http = new DocumentHandler(url =>
        {
            if (url.AbsolutePath == "/local.js")
            {
                return Redirect("https://elsewhere.example.org/external.js");
            }

            var response = Body(Encoding.UTF8.GetBytes("<script src='/local.js'></script><p>Visible</p>" +
                "<script>document.body.innerText='Changed'</script>"),
                "text/html");
            response.Headers.TryAddWithoutValidation("Content-Security-Policy", "script-src 'self'");
            return response;
        });
        using var reader = new WebDocumentReader(readers.Downloads, http);
        await using var session = reader.StartSession();
        var result = await session.ReadAsync(_pageUrl, [], "Visible", default);
        Assert.Contains("Evidence · Visible", result.Text);
        Assert.Contains(http.Urls, url => url.AbsolutePath == "/local.js");
        Assert.All(http.Urls, url => Assert.Equal(_pageUrl.Host, url.Host));
    }

    [Fact]
    public async Task InteractiveDispatchReturnsEvidenceAndRejectsMalformedRequestsAsync()
    {
        const string args = """{"url":"https://north-quay.example.org/departures.html","actions":""" +
            """[{"kind":"select","label":"Day","value":"Sunday"}],"find":"York"}""";
        var responses = new ScriptedHandler(Complete("a", Call("invalid", ToolNames.INTERACT_WEB_PAGE, "{}"),
            Call("read", ToolNames.INTERACT_WEB_PAGE, args)), Complete("b", Message("22:36")));
        using var reader = new WebDocumentReader(readers.Downloads,
            new InteractiveFixtureSite(Path.Combine(AppContext.BaseDirectory, "interactive-site")));
        using var run = new Session(responses, pages: reader);
        var result = await run.ConsoleSession.RunAsync(SimpleAgent.Hosting.Command.Parse(["ask",
            "Read the timetable"]), default);
        Assert.NotNull(result.Executions[0].Error);
        Assert.Contains("22:36 | York | 4", result.Executions[1].Output);
        Assert.Single(result.Sources);
        Assert.Contains("Selected", run.Output.ToString());
    }

    [Fact]
    public async Task SchemaAndDispatcherUseTheSameActionLimitAsync()
    {
        var batch = Enumerable.Repeat(new { kind = "click", label = "Next", value = "" }, PageAction.LIMIT + 1);
        string args = JsonSerializer.Serialize(new { url = _pageUrl, actions = batch, find = "" });
        var responses = new ScriptedHandler(Complete("a", Call("batch", ToolNames.INTERACT_WEB_PAGE, args)),
            Complete("b", Message("Done")));
        var http = new DocumentHandler(_ => throw new InvalidOperationException());
        using var reader = new WebDocumentReader(readers.Downloads, http);
        using var session = new Session(responses, pages: reader);
        var command = SimpleAgent.Hosting.Command.Parse(["ask", "Browse"]);
        var result = await session.ConsoleSession.RunAsync(command, default);

        var tool = responses.Requests[0].GetProperty("tools").EnumerateArray().Single(item =>
            item.TryGetProperty("name", out var name) && name.GetString() == ToolNames.INTERACT_WEB_PAGE);
        var actions = tool.GetProperty("parameters").GetProperty("properties").GetProperty("actions");
        Assert.Equal(PageAction.LIMIT, actions.GetProperty("maxItems").GetInt32());
        Assert.Contains($"{PageAction.LIMIT} total action attempts per page",
            tool.GetProperty("description").GetString());
        Assert.Contains($"at most {PageAction.LIMIT} actions", Assert.Single(result.Executions).Error);
        Assert.Empty(http.Urls);
    }

    [Fact]
    public async Task DisabledOrMalformedInteractionNeverLoadsAPageAsync()
    {
        var http = new DocumentHandler(_ => throw new InvalidOperationException());
        using var reader = new WebDocumentReader(readers.Downloads, http);
        await using var session = reader.StartSession();
        await Assert.ThrowsAsync<InvalidDataException>(() => session.ReadAsync(new Uri("http://127.0.0.1"),
            [], "", default));
        var actions = Enumerable.Repeat(new PageAction("click", "Open", ""), PageAction.LIMIT + 1).ToArray();
        var error = await Assert.ThrowsAsync<FormatException>(() => session.ReadAsync(_pageUrl, actions, "", default));
        Assert.Contains($"at most {PageAction.LIMIT} actions", error.Message);
        Assert.Throws<FormatException>(() => new PageAction("select", "Day", ""));
        Assert.Throws<FormatException>(() => new PageAction("click", "Submit", "data"));
        Assert.Empty(http.Urls);
        Assert.DoesNotContain(ToolNames.INTERACT_WEB_PAGE, new SimpleAgent.Models.Runs.AgentTask("Local",
            false, null).Tools);
    }
}
