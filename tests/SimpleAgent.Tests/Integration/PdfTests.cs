using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Integration")]
public sealed class PdfTests
{
    [Fact]
    public void SearchNormalizesWhitespaceAndKeepsPhysicalPageNumbers()
    {
        var pdf = new PdfTextDocument(["", "a\nDelivery  Window b", "delivery window",
            "Delivery window", "Delivery Window"]);
        string hits = pdf.Search("  DELiVery\twindow ");
        Assert.StartsWith("Matched 4 of 5 pages · showing 3", hits);
        Assert.Contains("Page 2 · offset=0: a Delivery Window b", hits);
        Assert.Contains("Page 4", hits);
        Assert.DoesNotContain("Page 5", hits);
        Assert.StartsWith("Matched 0", pdf.Search("absent"));
        Assert.Contains("end of page", pdf.ReadPage(1, 0));
        Assert.Throws<FormatException>(() => pdf.Search("  "));
        Assert.Throws<FormatException>(() => pdf.Search(new string('x', 81)));
    }

    [Fact]
    public void PageContinuationPreservesSupplementaryUnicodeAndChecksOffsets()
    {
        string first = new string('a', 1199);
        var pdf = new PdfTextDocument([first + "😀 tail"]);
        Assert.EndsWith("next_offset=1199\n" + first, pdf.ReadPage(1, 0));
        Assert.EndsWith("end of page\n😀 tail", pdf.ReadPage(1, 1199));
        Assert.Throws<FormatException>(() => pdf.ReadPage(1, 1200));
        Assert.Throws<FormatException>(() => pdf.ReadPage(1, -1));
        Assert.Throws<FormatException>(() => pdf.ReadPage(1, 4000));
        Assert.Throws<FormatException>(() => pdf.ReadPage(0, 0));
        Assert.Throws<FormatException>(() => pdf.ReadPage(2, 0));
    }

    [Fact]
    public void RetainsCompleteRecordsWithoutShiftingSearchOffsets()
    {
        var pdf = new PdfTextDocument(["  First   entry\r\n\r\nSecond\tentry\nThird"]);
        Assert.Contains("First entry Second entry", pdf.Search("entry Second"));
        var page = pdf.ReadPage(1, 0);
        Assert.Equal(["First entry", "Second entry", "Third"], DocumentRecords.Read(ToolNames.PDF_READ_PAGE, page));
        Assert.Equal(["Second entry", "Third"], DocumentRecords.Read(ToolNames.PDF_READ_PAGE, pdf.ReadPage(1, 3)));
        Assert.Empty(DocumentRecords.Read(ToolNames.PDF_READ_PAGE,
            new PdfTextDocument([new string('x', 1201)]).ReadPage(1, 0)));
    }

    [Fact]
    public void DistinguishesUniqueRevisionHeadingsFromMentionsAndAmbiguity()
    {
        const string current = "Current - signed\nW1 | 35";
        Assert.True(DocumentRecords.RequiresCurrentSignedPage("Используй текущую подписанную версию"));
        Assert.Equal(2, new PdfTextDocument(["Архив", "Актуальная — подписанная"]).CurrentSignedPage);
        Assert.Null(new PdfTextDocument([current, current]).CurrentSignedPage);
        Assert.Null(new PdfTextDocument(["Archive\n" + current]).CurrentSignedPage);
        Assert.Null(new PdfTextDocument(["See current signed page in next report"]).CurrentSignedPage);
        Assert.Equal(1, new PdfTextDocument([current, "Superseded"]).CurrentSignedPage);
        Assert.False(DocumentRecords.RequiresCurrentSignedPage("Give the exact row from the archived page."));
    }

    [Fact]
    public void LocalSnapshotAndEachRunHaveIndependentBounds()
    {
        Assert.Throws<InvalidDataException>(() => new PdfTextDocument(["", "  "]));
        Assert.Throws<InvalidDataException>(() => new PdfTextDocument(Enumerable.Repeat("X", 33)));
        Assert.Throws<InvalidDataException>(() => new PdfTextDocument([new string('x', 200001)]));
        var call = new FunctionCall(new ToolCallId("read"), ToolNames.PDF_READ_PAGE, "{}");
        var search = new FunctionCall(new ToolCallId("search"), ToolNames.PDF_SEARCH, "{}");
        var excerpt = ToolExecution.FromPdf(call, new string('y', AttachmentAllowance.MAX_PDF_CHARACTERS - 1));
        var allowance = new AttachmentAllowance();
        Assert.Same(excerpt, allowance.Admit(excerpt));
        var last = ToolExecution.FromPdf(search, "z");
        Assert.Same(last, allowance.Admit(last));
        Assert.Contains("budget exceeded", allowance.Admit(last).Error);
        Assert.Same(excerpt, new AttachmentAllowance().Admit(excerpt));
        Assert.Throws<ArgumentException>(() =>
            ToolExecution.FromPdf(new FunctionCall(new ToolCallId("calc"), ToolNames.CALCULATOR, "{}"), "x"));
    }
}
