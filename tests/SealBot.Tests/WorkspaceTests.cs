using System.IO;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Documents;
using Xunit;

namespace SealBot.Tests;

public sealed class WorkspaceTests : IDisposable
{
    [Fact]
    public void ReopensEvidenceOnlyForTheOriginalOwnerAndBranches()
    {
        var header = Archive.Append(Owner, null, Sample());
        var saved = Archive.Read(Owner, header);
        var evidence = Assert.Single(saved.Turns).Evidence;
        Assert.NotNull(evidence);
        Assert.Equal("private excerpt", Assert.Single(evidence.Passages).Text);
        Assert.DoesNotContain("private excerpt", saved.Context());
        var branch = Archive.Append(Owner, null, new ChatExchange("Next", "OK", [], "m"), new ChatOrigin(header, 1));
        Assert.NotNull(Archive.Read(Owner, branch).Turns[0].Evidence);
        var copy = Archive.Copy(Owner, Other, header);
        Assert.Null(Assert.Single(Archive.Read(Other, copy).Turns).Evidence);
        Archive.Delete(Owner, header);
        Assert.Equal(1L, Scalar("SELECT count(*) FROM evidence"));
    }

    [Fact]
    public void CorruptEvidenceLeavesTheTranscriptReadable()
    {
        var header = Archive.Append(Owner, null, Sample());
        Scalar("UPDATE evidence SET payload='{}'; SELECT 1");
        var turn = Assert.Single(Archive.Read(Owner, header).Turns);
        Assert.Null(turn.Evidence);
        Assert.True(turn.EvidenceUnavailable);
        Assert.Equal("Answer", turn.Answer);
    }

    private static ChatExchange Sample() => new("Question", "Answer", [], "m")
    {
        Evidence = new ChatEvidence([new KnowledgePassage("guide.md", "Text", "private excerpt")],
            new LibraryReport("Usage", ["Search"], ["L1"], []))
    };

    private long Scalar(string query)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_root.FullName, "history-v1.sqlite"),
            Pooling = false
        }.ConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = query;
        return (long)command.ExecuteScalar()!;
    }

    [Fact]
    public async Task RechecksOnlyRequestedFilesFromTheApprovedSelectionAsync()
    {
        string file = Path.Combine(_root.FullName, "guide.md");
        File.WriteAllText(file, "first");
        var version = new SourceVersion(SourceVersion.Identify(file),
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))));
        var index = new LibraryIndex(new LibraryEntry("Travel", [], null)
        {
            Indexed = true,
            Folder = _root.FullName
        }, _root.FullName);
        var captured = Sample().Evidence!;
        var stored = captured with { Report = captured.Report with { Versions = [version] } };
        var header = Archive.Append(Owner, null, Sample() with { Evidence = stored });
        var report = Assert.Single(Archive.Read(Owner, header).Turns).Evidence!.Report;
        Assert.Equal(version, Assert.Single(report.Versions));
        Assert.Contains("not checked", report.ComparedWith(null).Labels[0]);
        Assert.Contains("unchanged", report.ComparedWith(await index.CompareAsync([version], default)).Labels[0]);
        File.WriteAllText(file, "second");
        Assert.Contains("changed", report.ComparedWith(await index.CompareAsync([version], default)).Labels[0]);
        File.Delete(file);
        Assert.Contains("unavailable", report.ComparedWith(await index.CompareAsync([version], default)).Labels[0]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            index.CompareAsync([version], new CancellationToken(true)));
    }

    [Fact]
    public async Task ProjectsCheckOwnershipAndRevisionBeforeChangingMembershipAsync()
    {
        var store = Assert.IsAssignableFrom<IWorkspaceStore>(Archive);
        var header = Archive.Append(Owner, null, Sample());
        var model = new WorkspaceViewModel(store, Archive, Owner, header) { Name = "Travel" };
        await model.Create.ExecuteAsync();
        var original = Assert.Single(model.Projects);
        await model.AddChat.ExecuteAsync();
        await model.Inspect.ExecuteAsync();
        Assert.Contains("Answer", model.Preview);
        Assert.Empty(store.Projects(Other));
        Assert.Throws<InvalidOperationException>(() => store.SaveProject(Owner, original));
        var current = Assert.Single(store.Projects(Owner));
        Assert.Throws<InvalidOperationException>(() => store.DeleteProject(Other, current));
        var foreign = Archive.Append(Other, null, Sample());
        Assert.Throws<InvalidOperationException>(() => store.SaveProject(Owner, current with { Chats = [foreign] }));
        Assert.Equal(header.Id, Assert.Single(Assert.Single(store.Projects(Owner)).Chats).Id);
        store.DeleteProject(Owner, current);
        Assert.Empty(store.Projects(Owner));
        Assert.Single(Archive.Read(Owner, header).Turns);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProjectMemoryRequiresAnExplicitOneTimeDecisionAsync(bool consent)
    {
        var store = Assert.IsAssignableFrom<IWorkspaceStore>(Archive);
        var history = new HistoryViewModel(Archive, _ => Owner, (_, _) => Task.CompletedTask, () => { }, () => false);
        await history.InitializeAsync();
        await history.SaveAsync(Sample(), Owner);
        var project = ResearchProject.Create("Travel") with
        {
            Chats = [history.Active!],
            Details = new ProjectDetails { Memory = "Only refundable tickets" }
        };
        store.SaveProject(Owner, project);
        history.Confirm += _ => consent;
        history.WorkspaceRequested += model => model.UseMemory.Execute(null);
        await history.Workspace.ExecuteAsync();
        Assert.Equal(consent ? project.Details.Memory : null, await history.TakeMemoryAsync(default));
        Assert.Null(await history.TakeMemoryAsync(default));
        Assert.Empty(store.Projects(Other));
        await history.Workspace.ExecuteAsync();
        var current = Assert.Single(store.Projects(Owner));
        store.SaveProject(Owner, current with { Details = new ProjectDetails() });
        await Assert.ThrowsAsync<InvalidOperationException>(() => history.TakeMemoryAsync(default));
        Assert.DoesNotContain("refundable", Archive.Read(Owner, history.Active!).Context());
    }

    [Fact]
    public async Task MemoryEditorPersistsOnlyTheSelectedProjectAsync()
    {
        var store = Assert.IsAssignableFrom<IWorkspaceStore>(Archive);
        var model = new WorkspaceViewModel(store, Archive, Owner, null) { Name = "A" };
        await model.Create.ExecuteAsync();
        model.Memory = "A private fact";
        await model.SaveMemory.ExecuteAsync();
        model.Name = "B";
        await model.Create.ExecuteAsync();
        Assert.Empty(model.Memory);
        Assert.Equal("A private fact", store.Projects(Owner)[0].Details.Memory);
        Assert.Throws<ArgumentException>(() => new ProjectDetails { Memory = new string('x', 2001) }.Validate());
    }

    [Fact]
    public void GraphKeepsReferencesLocalToTheAnswerAndRejectsStaleMembership()
    {
        var store = Assert.IsAssignableFrom<IWorkspaceStore>(Archive);
        var first = Sample() with { Answer = "Policy says \"private excerpt\" [L1]." };
        var second = Sample() with { Answer = "\"invented\" [L1] [L9]" };
        var chat = Archive.Append(Owner, Archive.Append(Owner, null, first), second);
        store.SaveProject(Owner, ResearchProject.Create("Case") with { Chats = [chat] });
        var project = Assert.Single(store.Projects(Owner));
        var links = store.Capture(Owner, project).Links;
        Assert.Equal(3, links.Length);
        Assert.Equal("matched", links[0].Citation!.Verdict.Status);
        Assert.Contains("Policy says", links[0].Details);
        Assert.Equal("unsupported", links[1].Citation!.Verdict.Status);
        Assert.Null(links[2].Source);
        Assert.Equal(2, links[2].Position);
        Assert.Throws<InvalidOperationException>(() => store.Capture(Other, project));
        Archive.Delete(Owner, chat);
        Assert.Throws<InvalidOperationException>(() => store.Capture(Owner, project));
    }

    [Fact]
    public async Task NotebookPersistsQuestionsAndPinsFindingsAsync()
    {
        var store = Assert.IsAssignableFrom<IWorkspaceStore>(Archive);
        var model = new WorkspaceViewModel(store, Archive, Owner, null) { Name = "Policies" };
        await model.Create.ExecuteAsync();
        model.Kind = NotebookKind.Question;
        model.Draft = "Applicable year?";
        await model.AddEntry.ExecuteAsync();
        model.Kind = NotebookKind.Finding;
        model.Draft = "Written approval required";
        await model.AddEntry.ExecuteAsync();
        Assert.Equal(NotebookKind.Finding, model.Entries[0].Kind);
        model.Entry = model.Entries[1];
        await model.Resolve.ExecuteAsync();
        var reopened = new WorkspaceViewModel(store, Archive, Owner, null);
        await reopened.LoadAsync();
        Assert.True(reopened.Entries[1].Resolved);
        reopened.Entry = reopened.Entries[0];
        await reopened.Resolve.ExecuteAsync();
        Assert.Contains("question", reopened.Notice);
        reopened.Draft = "Approval optional";
        await reopened.UpdateEntry.ExecuteAsync();
        Assert.Equal("Approval optional", reopened.Entries[0].Text);
        reopened.Entry = reopened.Entries[0];
        reopened.Confirm = _ => true;
        await reopened.DeleteEntry.ExecuteAsync();
        Assert.Single(reopened.Entries);
        Assert.Empty(reopened.Memory);
    }

    [Theory]
    [InlineData(".md")]
    [InlineData(".pdf")]
    [InlineData(".docx")]
    public async Task ExportsReadableCitationsWithoutMemoryOrOverwriteAsync(string extension)
    {
        var store = Assert.IsAssignableFrom<IWorkspaceStore>(Archive);
        var turn = Sample() with { Answer = "Policy says \"private excerpt\" [L1]." };
        var chat = Archive.Append(Owner, null, turn);
        store.SaveProject(Owner, ResearchProject.Create("Travel") with
        {
            Chats = [chat],
            Details = new ProjectDetails
            {
                Memory = "NotForExport",
                Entries = [new NotebookEntry(Guid.NewGuid(), NotebookKind.Question, "Билеты", false)]
            }
        });
        var project = Assert.Single(store.Projects(Owner));
        string path = Path.Combine(_root.FullName, "report" + extension);
        store.ExportProject(Owner, project, path);
        byte[] bytes = File.ReadAllBytes(path);
        Assert.Throws<IOException>(() => store.ExportProject(Owner, project, path));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Throws<InvalidOperationException>(() => store.ExportProject(Other, project, path));
        using var stream = new MemoryStream(bytes);
        var file = await AgentHost.StandaloneAttachments.ReadAsync(stream, Path.GetFileName(path), true, default);
        string text = file.Pdf?.ReadPage(1, 0) ?? file.Word?.Find("guide.md", 1) ?? file.Content;
        Assert.Contains("guide.md", text);
        Assert.DoesNotContain("NotForExport", text);
        if (file.Word is not null)
        {
            Assert.Contains("Билеты", file.Word.Find("Билеты", 1));
        }
        else
        {
            Assert.Contains("Билеты", text);
            Assert.Contains("matched", text);
        }
    }

    [Fact]
    public async Task WorkspaceFiltersSourcesAndNavigatesToTheLinkedConversationAsync()
    {
        var store = Assert.IsAssignableFrom<IWorkspaceStore>(Archive);
        var chat = Archive.Append(Owner, null, Sample() with { Sources = ["Web · example.org"] });
        store.SaveProject(Owner, ResearchProject.Create("Review") with { Chats = [chat] });
        var model = new WorkspaceViewModel(store, Archive, Owner, null);
        await model.LoadAsync();
        await model.Explore.ExecuteAsync();
        Assert.Equal(2, model.Sources.Length);
        model.Filter = "GUIDE.MD";
        var source = Assert.Single(model.Sources);
        Assert.Equal(chat.Id, source.Chat.Id);
        await model.ContinueChat.ExecuteAsync(chat with { Id = Guid.NewGuid() });
        Assert.Null(model.RequestedChat);
        await model.ContinueChat.ExecuteAsync(source.Chat);
        Assert.Equal(chat.Id, model.RequestedChat?.Id);
    }

    [Fact]
    public Task DesktopLoadsTheWorkspaceWindowAsync() => AnswerViewTests.OnDesktopAsync(() =>
    {
        var store = Assert.IsAssignableFrom<IWorkspaceStore>(Archive);
        var model = new WorkspaceViewModel(store, Archive, Owner, null);
        var window = new WorkspaceWindow(model);
        Assert.Same(model, window.DataContext);
        Assert.Contains("Research workspace", window.Title);
        window.Close();
    });

    [Fact]
    public void UpgradesPreWorkspaceHistoryWithoutInventingEvidence()
    {
        var header = Archive.Append(Owner, null, new ChatExchange("Legacy", "Original", [], "m"));
        Scalar("""
            DROP TABLE project_details;
            DROP TABLE members;
            DROP TABLE projects;
            DROP TABLE evidence;
            PRAGMA user_version=3;
            SELECT 1
            """);
        var turn = Assert.Single(Archive.Read(Owner, header).Turns);
        Assert.Equal("Original", turn.Answer);
        Assert.Null(turn.Evidence);
        Assert.False(turn.EvidenceUnavailable);
        Assert.Equal(6L, Scalar("PRAGMA user_version"));
    }

    [Fact]
    public async Task PaginatesLongEvidenceAndRetainsLastLineAsync()
    {
        var store = Assert.IsAssignableFrom<IWorkspaceStore>(Archive);
        string body = string.Join("\n", Enumerable.Repeat("Long text " + new string('a', 180), 50));
        var chat = Archive.Append(Owner, null, Sample() with { Answer = body + "\nFinalMarker" });
        store.SaveProject(Owner, ResearchProject.Create("Pagination") with { Chats = [chat] });
        string path = Path.Combine(_root.FullName, "long.pdf");
        store.ExportProject(Owner, Assert.Single(store.Projects(Owner)), path);
        using var stream = File.OpenRead(path);
        var file = await AgentHost.StandaloneAttachments.ReadAsync(stream, "long.pdf", true, default);
        Assert.NotNull(file.Pdf);
        Assert.True(file.Pdf.PageCount > 1);
        Assert.Contains("FinalMarker", file.Pdf.Search("FinalMarker"));
    }

    [Fact]
    public void InvalidEvidenceAndStaleProjectsCannotPublishPartialReports()
    {
        var store = Assert.IsAssignableFrom<IWorkspaceStore>(Archive);
        var chat = Archive.Append(Owner, null, Sample());
        store.SaveProject(Owner, ResearchProject.Create("Privacy") with { Chats = [chat] });
        var project = Assert.Single(store.Projects(Owner));
        string path = Path.Combine(_root.FullName, "report.md");
        Assert.Throws<ArgumentException>(() => store.ExportProject(Owner, project, path + ".html"));
        Scalar("UPDATE evidence SET checksum='damaged'; SELECT 1");
        Assert.Throws<InvalidDataException>(() => store.ExportProject(Owner, project, path));
        Archive.Append(Owner, chat, Sample());
        Assert.Throws<InvalidOperationException>(() => store.ExportProject(Owner, project, path));
        Assert.False(File.Exists(path));
        Assert.Single(_root.GetFiles());
    }

    public void Dispose() => _root.Delete(true);

    private IChatArchive Archive => ChatArchive.Open(_root.FullName);
    private static ProviderIdentity Owner => new("https://example.test/", "m");
    private static ProviderIdentity Other => new("https://other.test/", "m");
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
}
