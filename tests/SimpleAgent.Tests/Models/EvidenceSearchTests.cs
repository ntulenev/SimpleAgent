using System.Text;
using System.Text.Json;
using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tools;
using SimpleAgent.OpenAI;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Models")]
public sealed class EvidenceSearchTests
{
    [Fact]
    public void SearchesTextLinesAndPhysicalPdfPagesAcrossTheTurnCatalog()
    {
        var local = Text("note.MD", "header\r\n\r\nProject   Alder: original\rnext line\nProject Alder: copy");
        var catalog = new DocumentCatalog();
        var pdf = Attachment.FromPdf("signed.pdf", new PdfTextDocument(["", "PROJECT\nALDER: approved."]));
        var address = new Uri("https://example.org/signed.pdf");
        catalog.Register(address, new WebDocument(address, pdf));
        var found = catalog.FindEvidence("  project\tAlder ", local, default);
        Assert.Equal(["local/note.MD · line 3", "web1/signed.pdf · page 2", "local/note.MD · line 5"],
            found.Hits.Select(hit => hit.Citation).ToArray());
        Assert.Equal(["Project Alder: original", "PROJECT ALDER: approved.", "Project Alder: copy"],
            found.Hits.Select(hit => hit.Quote).ToArray());
        Assert.Contains("3 matching locations in 2/2 sources", found.Summary);
        Assert.Empty(catalog.FindEvidence("original next", local, default).Hits);
    }

    [Fact]
    public void CapsResultsAndGivesOtherFilesAPlaceBeforeRepeatedMatches()
    {
        var catalog = new DocumentCatalog();
        var first = Text("items.txt", string.Join("\n", Enumerable.Range(1, 50).Select(i => $"ID {i}")));
        var second = Text("terms.md", "ID approved.");
        catalog.RegisterMember(new ArchiveMember(first.Name, first.Content.Length), first);
        catalog.RegisterMember(new ArchiveMember(second.Name, second.Content.Length), second);
        var found = catalog.FindEvidence("ID", null, default);
        Assert.Equal(5, found.Hits.Length);
        Assert.Equal("zip2/terms.md · line 1", found.Hits[1].Citation);
        Assert.Contains("51 matching locations in 2/2 sources · showing 5", found.Summary);
    }

    [Fact]
    public void ClipsAQuoteAroundItsMatchWithoutBreakingSurrogatePairs()
    {
        string line = new string('a', 100) + "😀" + new string('b', 47) + "Needle" + new string('x', 124) + "😀tail";
        var found = new DocumentCatalog().FindEvidence("needle", Text("test.txt", line), default);
        string quote = Assert.Single(found.Hits).Quote;
        Assert.Contains("Needle", quote);
        Assert.True(quote.Length <= 180);
        Assert.Equal(quote, new UTF8Encoding(false, true).GetString(new UTF8Encoding(false, true).GetBytes(quote)));
    }

    [Fact]
    public void MatchesPunctuationLiterallyAndRejectsEmptyOrOversizedPhrases()
    {
        var file = Text("memo.txt", "a.b\naxb");
        var box = new Toolbox();
        Assert.Single(box.Execute(new(new("test"), ToolNames.EVIDENCE_FIND, """{"query":"a.b"}"""), file).Search!.Hits);
        foreach (var query in new[] { "  ", new string('q', 81) })
        {
            var result = box.Execute(new(new("bad"), ToolNames.EVIDENCE_FIND, JsonSerializer.Serialize(new { query })),
                file);
            Assert.Contains("1 to 80", result.Error);
        }
        var absent = new DocumentCatalog().FindEvidence("unknown", file, default);
        Assert.Empty(absent.Hits);
        Assert.Contains("0/1 sources", absent.Summary);
        Assert.Throws<OperationCanceledException>(() =>
            new DocumentCatalog().FindEvidence("test", file, new CancellationToken(true)));
    }

    [Theory]
    [InlineData("data.json")]
    [InlineData("orders.csv")]
    [InlineData("page.html")]
    public void IgnoresIneligibleTextSnapshots(string name)
    {
        var file = Text(name, "reference");
        Assert.DoesNotContain(ToolNames.EVIDENCE_FIND, new AgentTask("Search", false, file).Tools);
        var result = new Toolbox().Execute(new(new("bad"), ToolNames.EVIDENCE_FIND, """{"query":"reference"}"""), file);
        Assert.Contains("Open a TXT", result.Error);
    }

    [Fact]
    public void ChargesPdfHitsAgainstTheSameAllowanceAsPageReadsAndLeavesTextUsable()
    {
        var file = Attachment.FromPdf("memo.pdf", new PdfTextDocument(["ABC allowed"]));
        var box = new Toolbox();
        var result = box.Execute(new(new("search"), ToolNames.EVIDENCE_FIND, """{"query":"abc"}"""), file);
        var allowance = new AttachmentAllowance();
        Assert.Same(result, allowance.Admit(result));
        var fill = ToolExecution.FromPdf(new(new("page"), ToolNames.PDF_READ_PAGE, "{}"),
            new string('x', AttachmentAllowance.MAX_PDF_CHARACTERS - result.Output.Length));
        Assert.Same(fill, allowance.Admit(fill));
        Assert.Contains("budget exceeded", allowance.Admit(result).Error);
        var text = box.Execute(new(new("text"), ToolNames.EVIDENCE_FIND, """{"query":"abc"}"""), Text("x.md", "ABC"));
        Assert.Same(text, allowance.Admit(text));
        Assert.Null(allowance.Admit(box.Execute(new(new("none"), ToolNames.EVIDENCE_FIND, """{"query":"xyz"}"""),
            file)).Error);
    }

    private static Attachment Text(string name, string content) => Attachment.FromUtf8(name,
        Encoding.UTF8.GetBytes(content));
}
