using System.IO;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Documents;
using Xunit;
using Xunit.Abstractions;

namespace SealBot.Tests;

public sealed class LibraryEvaluationTests(ITestOutputHelper log) : IDisposable
{
    [Fact]
    public async Task EvaluateRankAndSourceAccuracyAsync()
    {
        var documents = new Dictionary<string, string>
        {
            ["trains.md"] = "Use trains for short trips.",
            ["hotel.txt"] = "Hotel receipts are due within thirty days.",
            ["access.md"] = "Production deployment requires administrator approval.",
            ["team.md"] = "Team travel requires supervisor approval.",
            ["guide.txt"] = "Расходы на такси требуют согласования."
        };
        foreach (var (name, body) in documents)
        {
            File.WriteAllText(Path.Combine(_root.FullName, name), body);
        }
        var queries = new Dictionary<string, string>
        {
            ["short trips"] = "trains.md",
            ["hotel receipts"] = "hotel.txt",
            ["production deployment approval"] = "access.md",
            ["team supervisor approval"] = "team.md",
            ["расходы такси"] = "guide.txt",
            ["railway"] = "trains.md"
        };
        var service = new LibraryEmbeddingFixture();
        int top = 0;
        int verified = 0;
        int recalled = 0;
        int lexical = 0;
        foreach (var (question, expected) in queries)
        {
            var plain = await Index.SearchAsync(question, Loader, null, null, null, default);
            lexical += plain.Matches.Any(hit => hit.Passage.Document == expected) ? 1 : 0;
            var result = await Index.SearchAsync(question, Loader, service, null, null, default);
            var first = result.Matches.First().Passage;
            top += first.Document == expected ? 1 : 0;
            recalled += result.Matches.Any(hit => hit.Passage.Document == expected) ? 1 : 0;
            var task = await result.CreateTaskAsync(question, [], null, Loader, default);
            foreach (var match in task.Passages)
            {
                Assert.Equal(documents[match.Document], match.Text);
                Assert.Equal("Text · offset 0", match.Location);
                verified++;
            }
        }
        log.WriteLine($"RAG queries={queries.Count} lexical={lexical} hybrid={recalled} "
            + $"top1={top} verified={verified}");
        Assert.Equal(queries.Count - 1, lexical);
        Assert.Equal(queries.Count, top);
        Assert.Equal(queries.Count, recalled);
        service.Offline = true;
        Assert.Empty((await Index.SearchAsync("unrelated", Loader, service, null, null, default)).Matches);
        Assert.Single((await Index.SearchAsync("receipts", Loader, service, null, null, default)).Matches);
    }

    [Fact]
    public async Task BudgetRetainsTheMatchedTextAtTheCorrectOffsetAsync()
    {
        var text = new string('я', 800) + " железная дорога";
        File.WriteAllText(Path.Combine(_root.FullName, "travel.md"), text);
        var result = await Index.SearchAsync("дорога", Loader, null, 2048, null, default);
        var hit = Assert.Single(result.Matches).Passage;
        Assert.Contains("дорога", hit.Text);
        Assert.True(hit.Text.Length < text.Length);
        Assert.Equal($"Text · offset {text.Length - hit.Text.Length}", hit.Location);
        var task = await result.CreateTaskAsync("дорога", [], null, Loader, default);
        Assert.Equal(hit, Assert.Single(task.Passages));
    }

    [Fact]
    public void PreservePageAndWordLocations()
    {
        var pdf = Attachment.FromPdf("manual.pdf", new PdfTextDocument(["Intro", "Deployment permissions"]));
        var docx = Attachment.FromWord("rules.docx", new WordTextDocument(
            [new WordPassage("Terms", "Paragraph 3", "Supervisor approval")]));
        Assert.StartsWith("Page 2", KnowledgeBase.Split(pdf, default).Last().Location);
        Assert.StartsWith("Paragraph 3", KnowledgeBase.Split(docx, default).Single().Location);
    }

    [Fact]
    public async Task ThousandFilesRemainOutsideThePromptUntilMatchedAsync()
    {
        const int documents = 1000;
        for (int i = 0; i < documents; i++)
        {
            File.WriteAllText(Path.Combine(_root.FullName, $"record-{i}.txt"), $"Tracking parcel{i}");
        }
        var result = await Index.SearchAsync("parcel719", Loader, null, null, null, default);
        Assert.Equal(documents, result.Summary.Files);
        var task = await result.CreateTaskAsync("parcel719", [], null, Loader, default);
        Assert.Equal("record-719.txt", Assert.Single(task.Files).Name);
        Assert.Equal("Tracking parcel719", Assert.Single(task.Passages).Text);
        var reopened = await Index.SearchAsync("parcel719", Loader, null, null, null, default);
        Assert.Equal(0, reopened.Summary.Updated);
    }

    public void Dispose() => _root.Delete(true);

    private LibraryIndex Index => new(new LibraryEntry("Evaluation", [], null)
    {
        Indexed = true,
        Folder = _root.FullName
    }, Path.Combine(_root.FullName, "cache"));

    private static SimpleAgent.Abstractions.IAttachmentLoader Loader => AgentHost.StandaloneAttachments;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
}
