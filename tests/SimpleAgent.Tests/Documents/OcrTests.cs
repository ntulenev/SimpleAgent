using Microsoft.Extensions.DependencyInjection;
using SimpleAgent.Abstractions;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using SimpleAgent.Tools;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Documents")]
public sealed class OcrTests
{
    [Theory]
    [InlineData("dispatch-scan.pdf", 2, "NT-48271", "Page 2/2")]
    [InlineData("departures.png", 1, "21:47 York", "720 × 405 px")]
    public async Task OcrReturnsPhysicalPageEvidenceAsTextAsync(string file, int page, string expected, string header)
    {
        using var host = Composition.Build(Command.Parse(["demo"]));
        var responses = new ScriptedHandler(Complete("a", Call("scan", "ocr_read",
            $$"""{"page":{{page}},"region":null}""")),
            Complete("b", Message("done")));
        using var session = new Session(responses, ocr: host.Services.GetRequiredService<IOcrReader>());
        var path = Path.Combine(AppContext.BaseDirectory, "ocr", file);
        var run = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "Read the attachment.", "--file", path,
            "--no-web"]), default);
        var result = Assert.Single(run.Executions);
        Assert.Null(result.Error);
        Assert.Null(result.Image);
        Assert.Contains(header, result.Output);
        Assert.Contains(expected, result.Output);
        var item = responses.Requests[1].GetProperty("input")[0];
        Assert.Equal(result.Output, item.GetProperty("output").GetString());
        Assert.Contains("Evidence", session.Output.ToString());
    }

    [Fact]
    public async Task OcrCropRestrictsEvidenceAndOnlyValidRequestsSpendTheAllowanceAsync()
    {
        using var host = Composition.Build(Command.Parse(["demo"]));
        var tools = host.Services.GetRequiredService<ILocalTools>();
        var allowance = new AttachmentAllowance();
        var file = await AttachmentReader.LoadAsync(Path.Combine(AppContext.BaseDirectory,
            "ocr", "dispatch-scan.pdf"), default);
        Task<ToolExecution> ReadAsync(string args) => tools.ExecuteAsync(new FunctionCall(new ToolCallId("read"),
            ToolNames.OCR_READ, args), file, allowance, default);
        Assert.Contains("physical page", (await ReadAsync("""{"page":0,"region":null}""")).Error);
        Assert.Contains("percentages",
            (await ReadAsync("""{"page":2,"region":{"left":90,"top":0,"width":20,"height":3}}""")).Error);
        Assert.NotNull((await ReadAsync("{}")).Error);
        var result = await ReadAsync("""{"page":2,"region":{"left":0,"top":39,"width":98,"height":15}}""");
        Assert.Null(result.Error);
        Assert.Contains("crop x=", result.Output);
        Assert.Contains("NT-48271", result.Output);
        Assert.DoesNotContain("Parcel express", result.Output);
        var cover = await ReadAsync("""{"page":1,"region":null}""");
        Assert.Contains("Document index", cover.Output);
        Assert.DoesNotContain("NT-48271", cover.Output);
        Assert.Contains("attempts", (await ReadAsync("""{"page":2,"region":null}""")).Error);
    }

    [Fact]
    public async Task ScanWithSelectableFooterKeepsBothReadersAndWebDocumentsStayTextOnlyAsync()
    {
        var builder = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
        var page = builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
        var font = builder.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
        page.AddText("Footer", 12, new UglyToad.PdfPig.Core.PdfPoint(12, 12), font);
        var image = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "ocr", "departures.png"));
        page.AddPng(image, new UglyToad.PdfPig.Core.PdfRectangle(12, 80, 550, 385));
        using var pdf = new MemoryStream(builder.Build());
        var local = await PdfReader.LoadAsync(pdf, "board.pdf", default, allowLocalOcr: true);
        Assert.NotNull(local.Ocr);
        Assert.Contains("Footer", local.Pdf!.ReadPage(1, 0));
        pdf.Position = 0;
        var remote = await PdfReader.LoadAsync(pdf, "board.pdf", default);
        Assert.Null(remote.Ocr);
        using var scan = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "ocr", "dispatch-scan.pdf"));
        await Assert.ThrowsAsync<InvalidDataException>(() => PdfReader.LoadAsync(scan, "scan.pdf", default));
    }

    [Fact]
    public void OcrTextAndSourcesHaveIndependentBounds()
    {
        Assert.Contains("0 lines", OcrReader.Excerpt("page", " \n "));
        var many = OcrReader.Excerpt("page", string.Join('\n', Enumerable.Repeat("x", 15)));
        Assert.Contains("12 line(s) · excerpt clipped", many);
        var longLine = OcrReader.Excerpt("page", new string('x', 1500));
        Assert.Equal(1200, longLine.Split('\n')[1].Length);
        Assert.Throws<InvalidDataException>(() => OcrSource.FromImage([]));
        Assert.Throws<InvalidDataException>(() => OcrSource.FromPdf([1], 33));
        var source = OcrSource.FromPdf([1], 2);
        Assert.Throws<ArgumentException>(() => Attachment.FromScannedPdf("scan", source, new PdfTextDocument(["a"])));
        Assert.Throws<ArgumentException>(() => Attachment.FromScannedPdf("scan", OcrSource.FromImage([1])));
        Assert.Null(PdfTextDocument.FromScannablePages(["", " "]));
        Assert.True(PdfTextDocument.FromScannablePages(["a", ""])!.HasEmptyPages);
        Assert.Throws<InvalidDataException>(() => PdfTextDocument.FromScannablePages([new string(' ', 200001)]));
    }
}
