using SimpleAgent.Models.Documents;
using SimpleAgent.Models.Runs;
using SimpleAgent.Models.Tables;
using SimpleAgent.Models.Tools;
using SimpleAgent.Models.Turns;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Models")]
public sealed class DomainInvariantTests
{
    [Theory]
    [InlineData("incomplete", true)]
    [InlineData("failed", true)]
    [InlineData("completed", false)]
    [InlineData("unknown", false)]
    [InlineData("FAILED", false)]
    public void ReportedSearchFailuresRequireAnExactStatus(string status, bool failed)
    {
        Assert.Equal(failed, ToolCallStatus.IsFailure(status));
        Assert.Equal(failed, new ModelTurn(new("r"), [], "answer", [], null, ["failed", status]).AllSearchesFailed);
    }

    [Fact]
    public void NoSearchesAreNotAReportedFailure() =>
        Assert.False(new ModelTurn(new("r"), [], "answer", [], null, []).AllSearchesFailed);

    [Fact]
    public void DocumentFactoryChecksTheOriginalBytesAndPreservesText()
    {
        Assert.Equal("€", Attachment.FromUtf8("input.txt", "\uFEFF€"u8).Content);
        Assert.Equal("", Attachment.FromUtf8("empty.txt", []).Content);
        Assert.Throws<InvalidDataException>(() => Attachment.FromUtf8("binary.txt", "a\0b"u8));
        Assert.Throws<ArgumentException>(() => Attachment.FromUtf8(" ", []));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Local")]
    [InlineData("web")]
    [InlineData("web0")]
    [InlineData("web01")]
    [InlineData("web+1")]
    [InlineData("web2147483648")]
    public void DocumentHandlesRejectNoncanonicalNames(string handle) =>
        Assert.Throws<FormatException>(() => DocumentHandle.Parse(handle));

    [Theory]
    [InlineData("local")]
    [InlineData("zip1")]
    [InlineData("file1")]
    public void DownloadRejectsNonWebIdentifiers(string handle)
    {
        var call = new FunctionCall(new("open"), ToolNames.OPEN_DOCUMENT, "{}");
        var document = OrdersDocument();

        Assert.Throws<ArgumentException>("handle", () => ToolExecution.FromDocument(call, handle, document));
    }

    [Theory]
    [InlineData("local")]
    [InlineData("zip1")]
    [InlineData("file1")]
    public void DownloadRejectsNonWebHandles(string value)
    {
        var call = new FunctionCall(new("open"), ToolNames.OPEN_DOCUMENT, "{}");
        var document = OrdersDocument();
        var handle = DocumentHandle.Parse(value);

        Assert.Throws<ArgumentException>("handle", () => ToolExecution.FromWebDocument(call, handle, document));
    }

    [Fact]
    public void DownloadFactoriesPreserveTheWebReceiptAndSource()
    {
        var call = new FunctionCall(new("open"), ToolNames.OPEN_DOCUMENT, "{}");
        var document = OrdersDocument();
        var handle = DocumentHandle.ForWebDocument(1);

        var parsed = ToolExecution.FromDocument(call, "web1", document);
        var typed = ToolExecution.FromWebDocument(call, handle, document);

        Assert.All(new[] { parsed, typed }, result =>
        {
            Assert.Same(call, result.Call);
            Assert.Equal("web1 · orders.csv · 1 sheet(s) · https://example.org/orders.csv", result.Output);
            Assert.Equal(new SourceCitation("orders.csv", "https://example.org/orders.csv"), result.DocumentSource);
        });
    }

    [Fact]
    public void CatalogKeepsOneHandleForBothRedirectAddresses()
    {
        var requested = new Uri("https://example.org/download");
        var document = OrdersDocument();
        var final = document.Source;
        var file = document.File;
        var catalog = new DocumentCatalog();
        string wireName = catalog.Add(requested, document);
        Assert.Equal(DocumentHandle.ForWebDocument(1), DocumentHandle.Parse(wireName));
        Assert.Equal(wireName, catalog.Find(final));
        Assert.Equal(wireName, catalog.Add(final, document));
        Assert.Same(document, catalog.Get(wireName));
        Assert.Equal<string>(["local", "web1"], catalog.Handles(ToolNames.TABLE_READ, file));
        Assert.Empty(catalog.Handles(ToolNames.CALCULATOR, file));
        Assert.Throws<FormatException>(() => catalog.Resolve(DocumentHandle.Local));
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentHandle.ForWebDocument(0));
    }

    [Fact]
    public void SheetAttachmentsRejectMissingRowsAndInvalidTextSources()
    {
        var sheet = new TableSheet("Orders", [["Units", "Note"], ["2", null!], ["3"]]);
        Assert.Equal(string.Empty, sheet.At(2, 2));
        Assert.Equal(string.Empty, sheet.At(3, 2));
        Assert.Throws<ArgumentNullException>(() => new TableSheet("Orders", [null!]));
        Assert.Throws<ArgumentException>(() => Attachment.FromSheets("orders.csv", [null!]));
        var workbook = Attachment.FromSheets("orders.csv", [sheet]);
        Assert.Throws<ArgumentException>(() => Attachment.FromSheets("orders.csv", [sheet], workbook));
    }

    [Fact]
    public void ATaskOffersOnlyTheSelectedCapabilities()
    {
        var document = Attachment.FromUtf8("file.txt", []);
        Assert.Equal<string>([ToolNames.CALCULATOR, ToolNames.UNIT_CONVERT,
            ToolNames.DATE_MATH], new AgentTask("Hello", false, null).Tools);
        var task = new AgentTask("Read this.", true, document);
        Assert.Equal<string>([ToolNames.WEB, ToolNames.CALCULATOR, ToolNames.READ_FILE, ToolNames.OPEN_DOCUMENT,
            ToolNames.READ_WEB_PAGE, ToolNames.INTERACT_WEB_PAGE, ToolNames.READ_ARCHIVED_PAGE, ToolNames.ENTITY_LOOKUP,
            ToolNames.ENTITY_PATH, ToolNames.EVIDENCE_FIND,
            ToolNames.UNIT_CONVERT, ToolNames.DATE_MATH], task.Tools);
        Assert.Same(document, task.Attachment);
        Assert.Throws<ArgumentException>(() => new AgentTask(" ", false, null));
    }

    [Fact]
    public void ContinuationRejectsPartialDuplicateAndMismatchedResults()
    {
        var read = new FunctionCall(new("a"), ToolNames.READ_FILE, "{}");
        var calculate = new FunctionCall(new("b"), ToolNames.CALCULATOR, "{}");
        var turn = new ModelTurn(new("response"), [read, calculate], "", [], null);
        var result = ToolExecution.FromText(read, "hello");
        var failure = ToolExecution.Failed(calculate, "Invalid operation");
        var differentCall = ToolExecution.Failed(new(calculate.Id, ToolNames.READ_FILE, "{}"), "unavailable");
        Assert.Throws<ArgumentException>(() => new ToolContinuation(turn, [result]));
        Assert.Throws<ArgumentException>(() => new ToolContinuation(turn, [result, result]));
        Assert.Throws<ArgumentException>(() => new ToolContinuation(turn, [result, differentCall]));
        Assert.Throws<ArgumentException>(() => new ToolContinuation(turn, [result, null!]));
        Assert.Throws<ArgumentException>(() => new ToolContinuation(Final(), []));

        List<ToolExecution> outputs = [failure, result];
        var next = new ToolContinuation(turn, outputs);
        outputs.Clear();
        Assert.Equal(turn.Id, next.Origin.Id);
        Assert.Equal<ToolExecution>([failure, result], next.Outputs);
    }

    [Fact]
    public void ResultEvidenceMustBelongToTheToolThatRan()
    {
        var read = new FunctionCall(new("r"), ToolNames.READ_FILE, "{}");
        var calc = new FunctionCall(new("c"), ToolNames.CALCULATOR, "{}");
        var equation = Calculation.Evaluate(ArithmeticOperation.Divide, 3, 4);
        Assert.Equal("3 ÷ 4 = 0.75", ToolExecution.FromCalculation(calc, equation).Calculation!.Equation);
        Assert.Throws<ArgumentException>(() => ToolExecution.FromCalculation(read, equation));
        Assert.Throws<ArgumentException>(() => ToolExecution.FromText(calc, "0.75"));
        Assert.Throws<ArgumentException>(() => ToolExecution.Failed(calc, " "));
        Assert.Throws<OverflowException>(() => Calculation.Evaluate(ArithmeticOperation.Add, decimal.MaxValue, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Calculation.Evaluate((ArithmeticOperation)(-1), 0, 0));
    }

    [Fact]
    public void RejectsInvalidResponseEvidenceAtConstruction()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModelTurn(new("r"), [], "answer", [], -1));
        Assert.Throws<ArgumentException>(() => new ModelTurn(new("r"), [null!], "", [], null));
        Assert.Throws<ArgumentException>(() => new ModelTurn(new("r"), [], "answer", [null!], null));
        Assert.Throws<ArgumentException>(() => new SourceCitation("Missing URL", " "));
    }

    private static WebDocument OrdersDocument() =>
        new(new Uri("https://example.org/orders.csv"),
            Attachment.FromSheets("orders.csv", [new TableSheet("CSV", [["Orders"]])]));

    private static ModelTurn Final() => new(new("final"), [], "done", [], null);
}
