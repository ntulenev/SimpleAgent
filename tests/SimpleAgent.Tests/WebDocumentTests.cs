using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Tools;
using Xunit;

namespace SimpleAgent.Tests;

public sealed partial class RunTests
{
    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.2.3.4", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.5.1", false)]
    [InlineData("203.0.113.1", false)]
    [InlineData("::1", false)]
    [InlineData("fc00::1", false)]
    [InlineData("fe80::a", false)]
    [InlineData("64:ff9b::a00:1", false)]
    [InlineData("::ffff:192.168.1.1", false)]
    [InlineData("2001:db8::1", false)]
    [InlineData("2002:7f00:1::", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("2606:4700:4700::1111", true)]
    public void DocumentConnectionsRequireGlobalAddresses(string input, bool expected) =>
        Assert.Equal(expected, PublicHttps.IsPublic(IPAddress.Parse(input)));

    [Theory]
    [InlineData("http://example.org/a.csv")]
    [InlineData("file:///C:/test.csv")]
    [InlineData("https://user:pass@example.org/a.csv")]
    [InlineData("https://server.local/a.csv")]
    [InlineData("https://server/a.csv")]
    [InlineData("https://localhost/a.csv")]
    [InlineData("https://[::ffff:127.0.0.1]/a.csv")]
    public async Task PrivateOrInsecureUrlsFailBeforeTransportAsync(string address)
    {
        var http = new DocumentHandler(_ => throw new InvalidOperationException());
        using var reader = new WebDocumentReader(http);
        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync(new Uri(address), default));
        Assert.Empty(http.Urls);
    }

    [Theory]
    [InlineData("http://example.org/file", 1)]
    [InlineData("https://192.168.1.1/file", 1)]
    [InlineData("/loop", 5)]
    public async Task ValidatesEachRedirectAndLimitsHopsAsync(string location, int requests)
    {
        var http = new DocumentHandler(_ => Redirect(location));
        using var reader = new WebDocumentReader(http);
        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync(new Uri("https://example.org/a.pdf"), default));
        Assert.Equal(requests, http.Urls.Count);
    }

    [Theory]
    [InlineData("big.pdf", true)]
    [InlineData("big.csv", false)]
    public async Task EnforcesByteLimitsWithAndWithoutContentLengthAsync(string name, bool knownLength)
    {
        int limit = knownLength ? PdfReader.MAX_BYTES : SpreadsheetReader.MAX_BYTES;
        var stream = new MemoryStream(new byte[limit + 1]);
        using var reader = new WebDocumentReader(new DocumentHandler(_ =>
        {
            HttpContent content = knownLength ? new StreamContent(stream) : new StreamContent(new NonSeekable(stream));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync(new Uri("https://example.org/" + name), default));
        Assert.False(stream.CanRead);
    }

    [Theory]
    [InlineData("bad.csv", "text/html", "html")]
    [InlineData("bad.xlsx", "application/pdf", "csv")]
    [InlineData("bad.exe", "application/octet-stream", "csv")]
    [InlineData("bad.csv", "text/csv", "")]
    [InlineData("bad.xlsx", "application/octet-stream", "broken archive")]
    public async Task RejectsUnsupportedOrInvalidContentAsync(string name, string mediaType, string body)
    {
        using var reader = new WebDocumentReader(new DocumentHandler(_ => Body(Encoding.UTF8.GetBytes(body), mediaType)));
        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync(new Uri("https://example.org/" + name), default));
    }

    [Fact]
    public async Task CsvAndLocalAttachmentKeepSeparateHandlesAcrossModelTurnsAsync()
    {
        const string address = "https://example.org/dispatch.csv";
        const string open = """{"url":"https://example.org/dispatch.csv#download"}""";
        const string remote = """{"document":"web1","sheet":"CSV","range":"B2"}""";
        const string local = """{"document":"local","sheet":"Orders","range":"D2"}""";
        var http = new DocumentHandler(url => url.AbsolutePath.EndsWith(".csv", StringComparison.Ordinal)
            ? Redirect("/data") : Body("name,units\nNorth,17"u8.ToArray(), "text/csv"));
        using var reader = new WebDocumentReader(http);
        var responses = new ScriptedHandler(Complete("a", Call("open", "open_document", open),
            Call("initial-local", "table_read", """{"sheet":"Orders","range":"D2"}"""),
            Call("guessed", "table_read", remote)),
            Complete("b", Call("again", "open_document", """{"url":"https://example.org/data"}"""),
                Call("remote", "table_read", remote), Call("local", "table_read", local),
                Call("ambiguous", "table_read", """{"sheet":"Orders","range":"D2"}""")),
            Complete("end", Message("17 and 9.")));
        using var session = new Session(responses, documents: reader);
        var file = Path.Combine(AppContext.BaseDirectory, "tables", "orders.xlsx");
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", address, "--file", file]), default);
        Assert.Equal(2, http.Urls.Count);
        Assert.Equal("https://example.org/data", Assert.Single(result.Sources).Url);
        Assert.Equal(7, result.Executions.Length);
        Assert.Contains("web1", result.Executions[0].Output);
        Assert.Equal("""[["9"]]""", result.Executions[1].Output);
        Assert.Contains("Unknown web document handle", result.Executions[2].Error);
        Assert.Equal(result.Executions[0].Output, result.Executions[3].Output);
        Assert.Equal("""{"B2":"17"}""", result.Executions[4].Output);
        Assert.Equal("""{"D2":"9"}""", result.Executions[5].Output);
        Assert.Contains("Choose a document handle", result.Executions[6].Error);
        Assert.Equal("open_document", responses.Requests[0].GetProperty("tool_choice").GetProperty("name").GetString());
        var schema = responses.Requests[1].GetProperty("tools").EnumerateArray()
            .Single(t => t.GetProperty("name").GetString() == ToolNames.TABLE_READ);
        Assert.Equal(new[] { "local", "web1" }, schema.GetProperty("parameters").GetProperty("properties")
            .GetProperty("document").GetProperty("enum").EnumerateArray().Select(e => e.GetString()));
    }

    [Theory]
    [InlineData("media", "dispatch-note.pdf", "application/pdf", "pdf_read_page",
        """{"document":"web1","page":2,"offset":0}""", "14:30")]
    [InlineData("tables", "orders.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        "table_read", """{"document":"web1","sheet":"Orders","range":"D2"}""", """{"D2":"9"}""")]
    public async Task ExtensionlessResponsesUseTheExistingReaderAsync(string folder, string file, string mediaType,
        string tool, string arguments, string expected)
    {
        byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, folder, file));
        using var reader = new WebDocumentReader(new DocumentHandler(_ => Body(bytes, mediaType)));
        var responses = new ScriptedHandler(Complete("a", Call("open", "open_document", """{"url":"https://example.org/doc"}""")),
            Complete("b", Call("read", tool, arguments), Call("unknown", tool, arguments.Replace("web1", "web9"))),
            Complete("c", Message("Done.")));
        using var session = new Session(responses, documents: reader);
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Read https://example.org/doc"]), default);
        Assert.Contains(expected, result.Executions[1].Output);
        Assert.Contains("Unknown", result.Executions[2].Error);
        Assert.False(responses.Requests[0].TryGetProperty("tool_choice", out _));
    }

    [Fact]
    public async Task NoWebCannotDownloadEvenIfTheModelRequestsItAsync()
    {
        var http = new DocumentHandler(_ => throw new InvalidOperationException());
        using var reader = new WebDocumentReader(http);
        var responses = new ScriptedHandler(Complete("a", Call("try", "open_document", """{"url":"https://example.org/a.csv"}""")),
            Complete("end", Message("Unavailable.")));
        using var session = new Session(responses, documents: reader);
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "https://example.org/a.csv", "--no-web"]), default);
        Assert.Empty(http.Urls);
        Assert.False(responses.Requests[0].TryGetProperty("tool_choice", out _));
        Assert.Contains("disabled", Assert.Single(result.Executions).Error);
    }

    [Fact]
    public async Task CapsDistinctDocumentsPerTaskAndReportsRecoverableErrorsAsync()
    {
        var calls = Enumerable.Range(1, DocumentCatalog.MAX_DOCUMENTS + 1).Select(i =>
            Call($"open{i}", ToolNames.OPEN_DOCUMENT, JsonSerializer.Serialize(new { url = $"https://example.org/{i}.csv" })));
        var responses = new ScriptedHandler(Complete("a", Call("bad", ToolNames.OPEN_DOCUMENT, "{}")),
            Complete("b", calls.ToArray()), Complete("c", Message("Done.")));
        var http = new DocumentHandler(_ => Body("N\n3"u8.ToArray(), "text/plain"));
        using var reader = new WebDocumentReader(http);
        using var session = new Session(responses, documents: reader);
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Read the documents"]), default);
        Assert.NotNull(result.Executions[0].Error);
        Assert.Contains("limit", result.Executions[^1].Error);
        Assert.Equal(DocumentCatalog.MAX_DOCUMENTS, http.Urls.Count);
    }

    [Fact]
    public async Task ExtensionlessDownloadCanSupplyTheFormatInContentDispositionAsync()
    {
        using var reader = new WebDocumentReader(new DocumentHandler(_ =>
        {
            var response = Body("number\n123"u8.ToArray(), "application/octet-stream");
            response.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
            {
                FileNameStar = "report.csv"
            };
            return response;
        }));
        var opened = await reader.ReadAsync(new Uri("https://example.org/export"), default);
        Assert.Equal("report.csv", opened.File.Name);
        Assert.Equal("123", Assert.Single(opened.File.Sheets).At(2, 1));
    }

    [Fact]
    public async Task LocalAndRemotePdfExcerptsConsumeOneRunBudgetAsync()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "media", "dispatch-note.pdf");
        byte[] bytes = await File.ReadAllBytesAsync(file);
        using var reader = new WebDocumentReader(new DocumentHandler(_ => Body(bytes, "application/pdf")));
        var calls = Enumerable.Range(0, 40).Select(i => Call($"page{i}", ToolNames.PDF_READ_PAGE,
            JsonSerializer.Serialize(new { document = i % 2 == 0 ? "local" : "web1", page = 2, offset = 0 })));
        var responses = new ScriptedHandler(Complete("a", Call("open", ToolNames.OPEN_DOCUMENT,
            """{"url":"https://example.org/table.pdf"}""")), Complete("b", calls.ToArray()), Complete("c", Message("Done.")));
        using var session = new Session(responses, documents: reader);
        var result = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Read both PDFs.", "--file", file]), default);
        var pages = result.Executions.Skip(1).ToArray();
        Assert.Equal(pages[0].Output, pages[1].Output);
        Assert.Contains("budget exceeded", pages[^1].Error);
        int returned = pages.Where(page => page.Error is null).Sum(page => page.Output.Length);
        Assert.InRange(returned, AttachmentAllowance.MAX_PDF_CHARACTERS - pages[0].Output.Length + 1,
            AttachmentAllowance.MAX_PDF_CHARACTERS);
    }

    private static HttpResponseMessage Body(byte[] bytes, string mediaType)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private static HttpResponseMessage Redirect(string target) => new(HttpStatusCode.Redirect)
    {
        Headers = { Location = new Uri(target, UriKind.RelativeOrAbsolute) }
    };

    private sealed class DocumentHandler : HttpMessageHandler
    {
        internal DocumentHandler(Func<Uri, HttpResponseMessage> respond) => _respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Cookie"));
            Urls.Add(request.RequestUri!);
            return Task.FromResult(_respond(request.RequestUri!));
        }

        internal List<Uri> Urls { get; } = [];
        private readonly Func<Uri, HttpResponseMessage> _respond;
    }

    private sealed class NonSeekable : Stream
    {
        internal NonSeekable(Stream source) => _source = source;

        public override int Read(byte[] buffer, int offset, int count) => _source.Read(buffer, offset, count);
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _source.Dispose();
            }

            base.Dispose(disposing);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        private readonly Stream _source;
    }
}
