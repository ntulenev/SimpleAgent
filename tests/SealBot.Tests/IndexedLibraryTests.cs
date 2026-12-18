using System.IO;
using SimpleAgent.Models.Documents;
using Xunit;

namespace SealBot.Tests;

public sealed class IndexedLibraryTests : IDisposable
{
    [Fact]
    public void DiscoveryIncludesNestedDocumentsAndRejectsUnsupportedSelections()
    {
        var path = Write("sample.md", "Knowledge");
        var nested = Directory.CreateDirectory(Path.Combine(_root.FullName, "nested"));
        File.WriteAllText(Path.Combine(nested.FullName, "sample.md"), "Other");
        var hidden = Directory.CreateDirectory(Path.Combine(_root.FullName, ".private"));
        File.WriteAllText(Path.Combine(hidden.FullName, "private.txt"), "not selected");
        var image = Write("image.png", "ignored");
        var files = LibraryFiles.Discover([path], _root.FullName, default);
        Assert.Equal(2, files.Length);
        Assert.Contains(path, files);
        Assert.Throws<ArgumentException>(() => LibraryFiles.Discover([image], null, default));
        Assert.Throws<OperationCanceledException>(() =>
            LibraryFiles.Discover([], _root.FullName, new CancellationToken(true)));
    }

    [Fact]
    public void ChunksPreserveParagraphsOffsetsAndUnicode()
    {
        var first = new string('a', 500) + "\n\n";
        var body = first + new string('b', 959) + "🚂" + new string('c', 200);
        var file = Attachment.FromUtf8("sample.md", System.Text.Encoding.UTF8.GetBytes(body));
        var chunks = KnowledgeBase.Split(file, default).ToArray();
        Assert.Equal(first, chunks[0].Text);
        Assert.EndsWith("offset 502", chunks[1].Location);
        Assert.Equal(body, string.Concat(chunks.Select(chunk => chunk.Text)));
        Assert.All(chunks, chunk => Assert.False(char.IsHighSurrogate(chunk.Text[^1])));
        Assert.Throws<OperationCanceledException>(() =>
            KnowledgeBase.Split(file, new CancellationToken(true)).ToArray());
    }

    [Fact]
    public async Task IndexSurvivesReopeningAndFailedUpdatesAsync()
    {
        var path = Write("guide.md", "Deployment permissions");
        string index = Path.Combine(_root.FullName, "index.sqlite");
        using (var db = LibraryDatabase.Open(index))
        {
            var summary = await LibraryScan.RunAsync(db, [path], Loader, null, default);
            Assert.Equal(new IndexSummary(1, 1, 1, 0), summary);
        }
        using var reopened = LibraryDatabase.Open(index);
        Assert.Equal("guide.md", Assert.Single(LibraryDatabase.Search(reopened, "deployment", default))
            .Passage.Document);
        Assert.Empty(LibraryDatabase.Search(reopened, "+++ * \"\"", default));
        Write("guide.md", "Changed");
        var broken = Write("invalid.txt", "bad\0text");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            LibraryScan.RunAsync(reopened, [path, broken], Loader, null, default));
        Assert.Single(LibraryDatabase.Search(reopened, "deployment", default));
        Assert.Empty(LibraryDatabase.Search(reopened, "changed", default));
    }

    private static SimpleAgent.Abstractions.IAttachmentLoader Loader =>
        SimpleAgent.Hosting.AgentHost.StandaloneAttachments;

    [Fact]
    public async Task SemanticMatchesReuseCachedVectorsAndHonorCancellationAsync()
    {
        var files = new[] { Write("travel.txt", "Use trains"), Write("food.txt", "Bake bread") };
        using var db = LibraryDatabase.Open(Path.Combine(_root.FullName, "index.sqlite"));
        await LibraryScan.RunAsync(db, files, Loader, null, default);
        var service = new LibraryEmbeddingFixture();
        Assert.Empty(LibraryDatabase.Search(db, "railway", default));
        var match = Assert.Single(await LibraryVectors.SearchAsync(db, "railway", service, default));
        Assert.Equal("travel.txt", match.Passage.Document);
        Assert.Equal(3, service.Inputs);
        Assert.Single(await LibraryVectors.SearchAsync(db, "railway", service, default));
        Assert.Equal(4, service.Inputs);
        service.Offline = true;
        Assert.Empty(await LibraryVectors.SearchAsync(db, "railway", service, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            LibraryVectors.SearchAsync(db, "railway", service, new CancellationToken(true)));
    }

    [Fact]
    public void RankingFusesSignalsDiversifiesAndHonorsTheWindow()
    {
        var first = new IndexedPassage(1, "a", "hash", new("a.txt", "Text", "Rail passes"));
        var next = new IndexedPassage(2, "a", "hash", new("a.txt", "More", "Tickets"));
        var other = new IndexedPassage(3, "b", "hash", new("b", "Text", "Travel cards"));
        var duplicate = other with { Id = 4, Path = "c", Passage = first.Passage };
        var hits = LibraryRanking.Select("Rail", [first, next, duplicate], [first, other], null, default);
        Assert.Equal([first, other, next], hits.ToArray());
        Assert.Empty(LibraryRanking.Select("Rail", [first], [], 8, default));
        var file = Attachment.FromUtf8("a.txt", "Rail passes"u8);
        var task = SimpleAgent.Models.Runs.AgentTask.ForChat("Rail", [file], null);
        Assert.Throws<InvalidOperationException>(() => task.WithPassages([other.Passage], default));
        Assert.Throws<InvalidOperationException>(() => task.WithPassages([next.Passage], default));
    }

    [Fact]
    public async Task RefreshTracksChangesAndLoadsOnlyRelevantDocumentsAsync()
    {
        var path = Write("travel.md", "Berlin by train");
        var entry = new LibraryEntry("Guides", [], null) { Indexed = true, Folder = _root.FullName };
        var cache = new LibraryIndex(entry, Path.Combine(_root.FullName, "cache"));
        Write("unused.txt", "Unrelated");
        var before = await cache.SearchAsync("Berlin", Loader, null, null, null, default);
        Assert.Equal(2, before.Summary.Updated);
        var task = await before.CreateTaskAsync("Berlin", [], null, Loader, default);
        Assert.Equal("travel.md", Assert.Single(task.Files).Name);
        Assert.Equal("Berlin by train", Assert.Single(task.Passages).Text);
        var same = await cache.SearchAsync("Berlin", Loader, null, null, null, default);
        Assert.Equal(0, same.Summary.Updated);
        Write("travel.md", "Paris by train");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            before.CreateTaskAsync("Berlin", [], null, Loader, default));
        Assert.Empty((await cache.SearchAsync("Berlin", Loader, null, null, null, default)).Matches);
        File.Delete(path);
        var after = await cache.SearchAsync("Paris", Loader, null, null, null, default);
        Assert.Empty(after.Matches);
        Assert.Equal(1, after.Summary.Removed);
        cache.Clear();
        Assert.False(File.Exists(cache.Database));
    }

    [Fact]
    public async Task AnswerKeepsItsOwnLocatedReferencesAsync()
    {
        var passage = new KnowledgePassage("guide.pdf", "Page 3 · offset 12", "Original quote");
        var chat = new ChatFixture { LibraryPassages = [passage] };
        await using var model = chat.CreateModel(new DesktopFixture());
        model.Draft = "Find the guide";
        await model.Send.ExecuteAsync();
        chat.LibraryPassages = [];
        model.Draft = "Other";
        await model.Send.ExecuteAsync();
        var answers = model.Transcript.Entries.OfType<ChatMessage>()
            .Where(item => item.Kind == MessageKind.Answer).ToArray();
        Assert.Equal(passage, Assert.Single(answers[0].References));
        Assert.Empty(answers[1].References);
    }

    [Fact]
    public async Task EditorRequiresConsentPersistsFolderAndPreviewsResultsAsync()
    {
        Write("travel.md", "Berlin by train");
        var root = _root.FullName;
        var catalog = new LibraryCatalog(Path.Combine(root, "catalog.json"));
        var inputs = new DesktopInputLoader(Path.Combine(root, "cache"));
        ChatLibrary? active = null;
        var editor = new LibraryViewModel(catalog, SkillFixture.Loader, Loader, inputs, null,
            library => (active = library) is not null)
        {
            SelectFolder = () => root,
            Name = "Travel",
            Confirm = _ => false
        };
        await editor.AddFolder.ExecuteAsync();
        Assert.True(editor.Indexed);
        await editor.Activate.ExecuteAsync();
        Assert.Empty(catalog.Read());
        Assert.False(Directory.Exists(Path.Combine(root, "cache")));
        editor.Confirm = _ => true;
        await editor.Activate.ExecuteAsync();
        Assert.NotNull(active?.Index);
        Assert.Equal(root, Assert.Single(catalog.Read()).Folder);
        var reopened = new LibraryViewModel(catalog, SkillFixture.Loader, Loader, inputs, "Travel", _ => true)
        {
            Confirm = _ => true
        };
        await reopened.InitializeAsync();
        reopened.Query = "Berlin";
        await reopened.SearchIndex.ExecuteAsync();
        Assert.Contains("Berlin by train", reopened.Results);
        Assert.Contains("Files 1", reopened.Message);
        await reopened.ClearIndex.ExecuteAsync();
        Assert.False(File.Exists(active.Index.Database));
        var tasks = new LibraryViewModel(catalog, SkillFixture.Loader, Loader, inputs, "Travel", _ => true)
        {
            ForTask = true
        };
        await tasks.InitializeAsync();
        Assert.False(tasks.Activate.CanExecute(null));
    }

    private string Write(string name, string text)
    {
        string path = Path.Combine(_root.FullName, name);
        File.WriteAllText(path, text);
        return path;
    }

    public void Dispose() => _root.Delete(true);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
}
