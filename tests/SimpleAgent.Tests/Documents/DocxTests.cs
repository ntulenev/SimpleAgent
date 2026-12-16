using System.IO.Compression;
using System.Text;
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
public sealed class DocxTests
{
    [Fact]
    public async Task WordAttachmentSuppliesOnlyTheRequestedEvidenceAsync()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "docx", "dispatch-brief.docx");
        var responses = new ScriptedHandler(Complete("a", Call("row", "docx_find",
            """{"query":"elm  quay","occurrence":1}""")),
            Complete("b", Message("17")));
        using var session = new Session(responses);
        var run = await session.ConsoleSession.RunAsync(Command.Parse(["ask", "How many sealed crates?", "--file", file,
            "--no-web"]), default);
        Assert.Equal("17", run.Answer);
        var first = responses.Requests[0];
        Assert.Equal("How many sealed crates?", first.GetProperty("input").GetString());
        var tools = first.GetProperty("tools").EnumerateArray().ToArray();
        Assert.Equal(["calculator", "docx_find", "unit_convert", "date_math"],
            tools.Select(t => t.GetProperty("name").GetString()));
        Assert.True(tools[1].GetProperty("strict").GetBoolean());
        var output = responses.Requests[1].GetProperty("input")[0].GetProperty("output").GetString();
        Assert.Contains("Table 1, row 3 · Packing list", output);
        Assert.Contains("Destination = Elm Quay | Sealed crates = 17 | Loading bay = C4", output);
        Assert.DoesNotContain("18:35", output);
        Assert.Contains("8 searchable passages", session.Output.ToString());
    }

    [Fact]
    public void WordStylesSplitRunsAndVisibleFieldResultsAreSearchableInBodyOrder()
    {
        const string styles = """
            <w:style w:type="paragraph" w:styleId="Base"><w:pPr><w:outlineLvl w:val="1"/></w:pPr></w:style>
            <w:style w:type="paragraph" w:styleId="Custom"><w:basedOn w:val="Base"/></w:style>
            """;
        const string body = """
            <w:p><w:pPr><w:pStyle w:val="Custom"/></w:pPr><w:r><w:t>Dispatch</w:t></w:r></w:p>
            <w:sdt><w:sdtContent><w:p><w:r><w:t>Collec</w:t></w:r><w:r><w:t>tion</w:t><w:tab/><w:t>cutoff</w:t></w:r>
            <w:r><w:rPr><w:vanish/></w:rPr><w:t>hidden note</w:t></w:r>
            <w:del><w:r><w:delText>old cutoff</w:delText></w:r></w:del>
            <w:r><w:instrText>unexecuted field</w:instrText></w:r><w:r><w:br/><w:t>18:35</w:t></w:r>
            </w:p></w:sdtContent></w:sdt>
            <w:p><w:r><w:t>Second handover</w:t></w:r></w:p>
            """;
        using var package = WordPackage(body, styles);
        var doc = DocxReader.Load(package, "file.docx", default).Word!;
        Assert.Equal(2, doc.PassageCount);
        Assert.Equal("Match 1/2 · Paragraph 2 · Dispatch\nCollection cutoff 18:35", doc.Find("dispatch", 1));
        Assert.Contains("Second handover", doc.Find("dispatch", 2));
        Assert.Contains("18:35", doc.Find("collection   CUTOFF", 1));
        Assert.StartsWith("No matching", doc.Find("hidden note", 1));
        Assert.StartsWith("No matching", doc.Find("unexecuted field", 1));
    }

    [Fact]
    public void MergedCellsKeepSourceOrderWithoutMislabelingAValue()
    {
        const string body = """
            <w:p><w:pPr><w:outlineLvl w:val="0"/></w:pPr><w:r><w:t>Loads</w:t></w:r></w:p>
            <w:tbl><w:tr><w:tc><w:p><w:r><w:t>Bay</w:t></w:r></w:p></w:tc>
            <w:tc><w:p><w:r><w:t>Crates</w:t></w:r></w:p></w:tc></w:tr>
            <w:tr><w:tc><w:tcPr><w:gridSpan w:val="2"/></w:tcPr><w:p><w:r><w:t>Combined load</w:t></w:r></w:p>
            </w:tc></w:tr></w:tbl>
            """;
        using var package = WordPackage(body);
        var output = DocxReader.Load(package, "test.docx", default).Word!.Find("combined", 1);
        Assert.Equal("Match 1/1 · Table 1, row 2 · Loads\nCombined load", output);
    }

    [Fact]
    public void NestedTablesKeepIndependentHeadersAndOccurrencesInSourceOrder()
    {
        const string body = """
            <w:tbl><w:tr><w:tc><w:p><w:r><w:t>Dispatch</w:t></w:r></w:p></w:tc></w:tr>
            <w:tr><w:tc><w:p><w:r><w:t>First</w:t></w:r></w:p>
            <w:tbl><w:tr><w:tc><w:p><w:r><w:t>Item</w:t></w:r></w:p></w:tc></w:tr>
            <w:tr><w:tc><w:p><w:r><w:t>Shared label</w:t></w:r></w:p></w:tc></w:tr></w:tbl></w:tc></w:tr>
            <w:tr><w:tc><w:p><w:r><w:t>Shared label</w:t></w:r></w:p></w:tc></w:tr></w:tbl>
            """;
        using var package = WordPackage(body);
        var doc = DocxReader.Load(package, "tables.docx", default).Word!;
        Assert.Contains("Table 2, row 2 · Document body\nItem = Shared label", doc.Find("shared label", 1));
        Assert.Contains("Table 1, row 3 · Document body\nDispatch = Shared label", doc.Find("shared label", 2));
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("  ", 1)]
    [InlineData("x", 0)]
    [InlineData("x", 2)]
    public void RejectsInvalidWordLookup(string query, int occurrence)
    {
        var doc = new WordTextDocument([new("Heading", "Paragraph 1", "x")]);
        Assert.Throws<FormatException>(() => doc.Find(query, occurrence));
        Assert.Throws<FormatException>(() => doc.Find(new string('x', 121), 1));
    }

    [Fact]
    public void WordIndexAndOutputAreBoundedForEachTask()
    {
        const string location = "Paragraph 1";
        var text = string.Concat(Enumerable.Repeat("😀", 1800)) + " final marker";
        var doc = new WordTextDocument([new("Overview", location, text)]);
        var excerpt = doc.Find("final marker", 1);
        Assert.Contains("final marker", excerpt);
        Assert.InRange(excerpt.Length, 1, 1200);
        Assert.Equal(excerpt, new UTF8Encoding(false, true).GetString(new UTF8Encoding(false, true).GetBytes(excerpt)));
        Assert.Throws<InvalidDataException>(() => new WordTextDocument([]));
        Assert.Throws<InvalidDataException>(() => new WordTextDocument([new("Overview",
            location, new string('x', 200001))]));
        Assert.Throws<InvalidDataException>(() => new WordTextDocument(Enumerable.Repeat(new WordPassage("h",
            "p", "v"), 4097)));
        var call = new FunctionCall(new ToolCallId("find"), ToolNames.DOCX_FIND, "{}");
        var result = ToolExecution.FromWord(call, excerpt);
        var allowance = new AttachmentAllowance();
        for (int i = 0; i < 3; i++)
        {
            Assert.Same(result, allowance.Admit(result));
        }

        Assert.Contains("budget exceeded", allowance.Admit(result).Error);
        Assert.Same(result, new AttachmentAllowance().Admit(result));
    }

    [Fact]
    public void InvalidOversizedAndEmptyWordPackagesAreRejected()
    {
        using var invalid = new MemoryStream("not a ZIP"u8.ToArray());
        using var large = new MemoryStream(new byte[2 * 1024 * 1024 + 1]);
        using var empty = WordPackage("<w:p/>");
        using var malformed = WordPackage("<w:p>");
        foreach (var file in new[] { invalid, large, empty, malformed })
        {
            Assert.Throws<InvalidDataException>(() => DocxReader.Load(file, "test.docx", default));
        }

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => DocxReader.Load(empty, "test.docx", cancelled.Token));
    }

    [Fact]
    public void RejectsExcessiveExpandedBytesAndEntryCountBeforeOpeningTheMainPart()
    {
        foreach (bool manyEntries in new[] { false, true })
        {
            using var data = new MemoryStream();
            using (var zip = new ZipArchive(data, ZipArchiveMode.Create, true))
            {
                if (manyEntries)
                {
                    for (int i = 0; i < 513; i++)
                    {
                        zip.CreateEntry(i.ToString());
                    }
                }
                else
                {
                    using var part = zip.CreateEntry("large.xml").Open();
                    part.Write(new byte[16 * 1024 * 1024 + 1]);
                }
            }

            data.Position = 0;
            Assert.Contains("expanded size or package entry limit",
                Assert.Throws<InvalidDataException>(() => DocxReader.Load(data, "test.docx", default)).Message);
        }
    }

    private static MemoryStream WordPackage(string body, string styles = "")
    {
        const string packageNs = "http://schemas.openxmlformats.org/package/2006";
        const string officeNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const string wordNs = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        const string mime = "application/vnd.openxmlformats-officedocument.wordprocessingml.";
        var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
        {
            void Part(string name, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(xml);
            }

            Part("[Content_Types].xml", $"""
                <Types xmlns="{packageNs}/content-types">
                <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                <Override PartName="/word/document.xml" ContentType="{mime}document.main+xml"/>
                <Override PartName="/word/styles.xml" ContentType="{mime}styles+xml"/></Types>
                """);
            Part("_rels/.rels", $"""
                <Relationships xmlns="{packageNs}/relationships"><Relationship Id="main"
                Type="{officeNs}/officeDocument" Target="word/document.xml"/></Relationships>
                """);
            Part("word/document.xml", $"""<w:document xmlns:w="{wordNs}"><w:body>{body}</w:body></w:document>""");
            Part("word/_rels/document.xml.rels", $"""
                <Relationships xmlns="{packageNs}/relationships"><Relationship Id="sty"
                Type="{officeNs}/styles" Target="styles.xml"/></Relationships>
                """);
            Part("word/styles.xml", $"""<w:styles xmlns:w="{wordNs}">{styles}</w:styles>""");
        }

        file.Position = 0;
        return file;
    }
}
