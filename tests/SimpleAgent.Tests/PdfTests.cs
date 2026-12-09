using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using Xunit;

namespace SimpleAgent.Tests;

public sealed class PdfTests
{
    [Fact]
    public void SearchNormalizesWhitespaceAndKeepsPhysicalPageNumbers()
    {
        var pdf = new PdfTextDocument(["", "a\nDelivery  Window b", "delivery window", "Delivery window", "Delivery Window"]);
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
