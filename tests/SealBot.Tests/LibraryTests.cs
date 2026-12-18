using System.IO;
using SimpleAgent.Models.Documents;
using SimpleAgent.Skills;
using Xunit;

namespace SealBot.Tests;

public sealed class LibraryTests : IDisposable
{
    [Theory]
    [InlineData(true, "for this task")]
    [InlineData(false, "Start a new chat")]
    public async Task ConfirmationDescribesTheActualDestinationAsync(bool forTask, string expected)
    {
        string? prompt = null;
        var editor = new LibraryViewModel(Catalog, Skills, Loader, Inputs, null, _ => false)
        {
            ForTask = forTask,
            Name = "Docs",
            SelectFiles = () => [Path.Combine(_root.FullName, "one.md")],
            Confirm = message =>
            {
                prompt = message;
                return false;
            }
        };
        await editor.AddFiles.ExecuteAsync();
        await editor.Activate.ExecuteAsync();
        Assert.Contains(expected, prompt);
        Assert.Empty(Catalog.Read());
    }

    [Fact]
    public async Task LoadingCatalogYieldsAndIgnoresResultsAfterCloseAsync()
    {
        var delayed = new DelayedCatalog();
        var editor = new LibraryViewModel(delayed, Skills, Loader, Inputs, null, _ => false);
        var loading = editor.InitializeAsync();
        try
        {
            await delayed.Started.Task.WaitAsync(DelayedCatalog.TimeoutLimit);
            Assert.False(editor.Idle);
            Assert.False(editor.Activate.CanExecute(null));
            editor.Cancel();
        }
        finally
        {
            delayed.Resume.TrySetResult();
            await loading.WaitAsync(DelayedCatalog.TimeoutLimit);
        }
        Assert.True(editor.Idle);
        Assert.Empty(editor.Entries);
        Assert.Contains("cancelled", editor.Message);
    }

    [Fact]
    public void RequiresCatalogPathAtConstruction()
    {
        Assert.Throws<ArgumentNullException>("path", () => new LibraryCatalog(null!));
        Assert.Throws<ArgumentException>("path", () => new LibraryCatalog(" "));
    }

    [Fact]
    public async Task OutdatedEditorCannotRecreateOrOverwriteAnotherSelectionAsync()
    {
        var entry = new LibraryEntry("Guides", [Path.Combine(_root.FullName, "a.md")], null);
        await Catalog.SaveAsync(entry, null, default);
        var original = Assert.Single(Catalog.Read());
        var changed = entry with { Documents = [Path.Combine(_root.FullName, "b.md")] };
        await Catalog.SaveAsync(changed, original, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Catalog.DeleteAsync(original, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Catalog.SaveAsync(entry, original, default));
        await Catalog.DeleteAsync(changed, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Catalog.SaveAsync(changed with { Name = "Notes" }, changed, default));
        Assert.Empty(Catalog.Read());
    }

    [Fact]
    public async Task SeparateCatalogsSerializeConcurrentEditsAsync()
    {
        var file = Path.Combine(_root.FullName, "notes.md");
        var first = new LibraryEntry("A", [file], null);
        var second = first with { Name = "B" };
        await Task.WhenAll(Catalog.SaveAsync(first, null, default), Catalog.SaveAsync(second, null, default));
        Assert.Equal(["A", "B"], Catalog.Read().Select(entry => entry.Name));
        await Task.WhenAll(Catalog.DeleteAsync(first, default),
            Catalog.SaveAsync(first with { Name = "C" }, null, default));
        Assert.Equal(["B", "C"], Catalog.Read().Select(entry => entry.Name));
        using var lease = File.Open(CatalogPath + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var cancellation = new CancellationTokenSource();
        var blocked = Catalog.DeleteAsync(second, cancellation.Token);
        Assert.False(blocked.IsCompleted);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => blocked);
        Assert.Equal(2, Catalog.Read().Length);
    }

    [Fact]
    public async Task ReopensOnlyPathsAndKeepsTheOriginalFilesWhenDeletingAsync()
    {
        var path = Path.Combine(_root.FullName, "travel.md");
        await File.WriteAllTextAsync(path, "Railway private text");
        ChatLibrary? active = null;
        var model = new LibraryViewModel(Catalog, Skills, Loader, Inputs, null,
            value => { active = value; return true; })
        {
            Name = "Travel",
            SelectFiles = () => [path, path],
            Confirm = _ => false
        };
        await model.AddFiles.ExecuteAsync();
        Assert.Single(model.Files);
        await model.Activate.ExecuteAsync();
        Assert.Null(active);
        Assert.Empty(Catalog.Read());
        model.Confirm = _ => true;
        await model.Activate.ExecuteAsync();
        Assert.NotNull(active);
        Assert.DoesNotContain("private text", await File.ReadAllTextAsync(CatalogPath));
        Assert.Single(Catalog.Read());
        await File.WriteAllTextAsync(path, "Different content");
        var attachment = Attachment.FromUtf8("current.txt", "user attachment"u8);
        var task = active.CreateTask("Railway", [attachment], null, default);
        Assert.Equal(2, task.Files.Length);
        Assert.Same(attachment, task.Attachment);
        Assert.Equal("Railway private text", Assert.Single(task.Passages).Text);
        var next = active.CreateTask("Railway", [attachment], new("previous"), default);
        Assert.Equal(2, next.Files.Length);
        Assert.Equal("previous", next.PreviousResponse!.Value);
        Assert.Throws<ArgumentException>(() =>
            active.CreateTask("Railway", [Attachment.FromUtf8("TRAVEL.md", "x"u8)], null, default));
        await model.Disable.ExecuteAsync();
        Assert.Null(active);
        var reopened = new LibraryViewModel(Catalog, Skills, Loader, Inputs, null, _ => true) { Confirm = _ => true };
        await reopened.InitializeAsync();
        Assert.Null(reopened.Selected);
        reopened.Selected = Assert.Single(reopened.Entries);
        Assert.Equal(path, Assert.Single(reopened.Files));
        await reopened.Delete.ExecuteAsync();
        Assert.Empty(Catalog.Read());
        Assert.True(File.Exists(path));
    }

    [Theory]
    [InlineData("Guides")]
    [InlineData("guides")]
    public async Task RejectsAmbiguousLibraryNamesBeforeWritingAsync(string duplicate)
    {
        var entry = new LibraryEntry("Guides", [Path.Combine(_root.FullName, "one.txt")], null);
        var other = new LibraryEntry(duplicate, [Path.Combine(_root.FullName, "two.txt")], null);
        var json = System.Text.Json.JsonSerializer.Serialize(new[] { entry, other });
        await File.WriteAllTextAsync(CatalogPath, json);
        Assert.Throws<InvalidDataException>(() => Catalog.Read());
        await Assert.ThrowsAsync<InvalidDataException>(() => Catalog.DeleteAsync(entry, default));
        await Assert.ThrowsAsync<InvalidDataException>(() => Catalog.SaveAsync(other, entry, default));
        Assert.Equal(json, await File.ReadAllTextAsync(CatalogPath));
    }

    [Fact]
    public async Task RequiresReviewAfterSkillChangesAndSupportsStandaloneSkillsAsync()
    {
        var skill = _root.CreateSubdirectory("inspect");
        var path = Path.Combine(skill.FullName, "SKILL.md");
        await File.WriteAllTextAsync(path, "---\nname: inspect\ndescription: Check\n---\nPrivate instructions");
        ChatLibrary? active = null;
        var model = new LibraryViewModel(Catalog, Skills, Loader, Inputs, null,
            value => { active = value; return true; })
        {
            SelectSkill = () => path,
            Confirm = _ => true
        };
        await model.ChooseSkill.ExecuteAsync();
        Assert.Equal("inspect", model.Name);
        Assert.Contains("Private instructions", model.Preview);
        await File.AppendAllTextAsync(path, " updated");
        await model.Activate.ExecuteAsync();
        Assert.Contains("changed", model.Message);
        Assert.Null(active);
        Assert.Empty(Catalog.Read());
        await model.ChooseSkill.ExecuteAsync();
        await model.Activate.ExecuteAsync();
        Assert.NotNull(active);
        Assert.Empty(active.Knowledge.Documents);
        Assert.Contains("updated", active.Preview);
        Assert.DoesNotContain("Private instructions", await File.ReadAllTextAsync(CatalogPath));
        await model.ClearSkill.ExecuteAsync();
        Assert.False(model.Activate.CanExecute(null));
    }

    [Fact]
    public async Task BrokenDocumentsLeaveTheChatAndSavedEntryAloneAsync()
    {
        var file = Path.Combine(_root.FullName, "missing.md");
        var model = new LibraryViewModel(Catalog, Skills, Loader, Inputs, null,
            _ => throw new InvalidOperationException("Unexpected reset"))
        {
            Name = "Guides",
            SelectFiles = () => [file],
            Confirm = _ => true
        };
        await model.AddFiles.ExecuteAsync();
        await model.Activate.ExecuteAsync();
        Assert.True(model.Idle);
        Assert.Contains("missing.md", model.Message);
        Assert.Empty(Catalog.Read());
        await model.RemoveFile.ExecuteAsync(file);
        Assert.Empty(model.Files);
        Assert.False(model.Activate.CanExecute(null));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Inputs.OpenAsync(new LibraryEntry("Guides", [file], null), null, Skills, Loader,
                new CancellationToken(true)));
    }

    [Fact]
    public async Task CatalogSupportsRenamingAndRejectsDuplicateNamesAndRemotePathsAsync()
    {
        var file = Path.Combine(_root.FullName, "guide.md");
        var entry = new LibraryEntry("Guides", [file], null);
        await Catalog.SaveAsync(entry, null, default);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Catalog.SaveAsync(entry with { Name = "guides" }, null, default));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Catalog.SaveAsync(new("Remote", [@"\\server\files\abc.md"], null), null, default));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Catalog.SaveAsync(new("Bad", [file + ".exe"], null), null, default));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Catalog.SaveAsync(new("Bad", [], file), null, default));
        await Catalog.SaveAsync(entry with { Name = "Updated" }, entry, default);
        Assert.Equal("Updated", Assert.Single(Catalog.Read()).Name);
    }

    [Fact]
    public async Task SwitchResetsConversationOnlyAfterConfirmedLoadAsync()
    {
        var path = Path.Combine(_root.FullName, "travel.md");
        await File.WriteAllTextAsync(path, "Railway text");
        var chat = new ChatFixture();
        await using var model = chat.CreateModel(new DesktopFixture());
        model.Draft = "Previous draft";
        var editor = model.CreateLibraryEditor(Catalog);
        editor.Name = "Travel";
        editor.SelectFiles = () => [path];
        await editor.AddFiles.ExecuteAsync();
        editor.Confirm = _ => false;
        await editor.Activate.ExecuteAsync();
        Assert.Equal(0, chat.Resets);
        Assert.Equal("Previous draft", model.Draft);
        editor.Confirm = _ => true;
        await editor.Activate.ExecuteAsync();
        Assert.Equal(1, chat.Resets);
        Assert.Empty(model.Draft);
        Assert.Equal("Travel", model.LibraryLabel);
        Assert.True(model.LibraryActive);
        await model.NewChat.ExecuteAsync();
        Assert.True(model.LibraryActive);
        var reopened = model.CreateLibraryEditor(Catalog);
        reopened.Confirm = _ => true;
        await reopened.Disable.ExecuteAsync();
        Assert.Null(chat.Library);
        Assert.False(model.LibraryActive);
        Assert.Equal(3, chat.Resets);
    }

    [Fact]
    public async Task LockedCatalogKeepsTheOriginalAndDoesNotResetTheChatAsync()
    {
        var path = Path.Combine(_root.FullName, "guide.md");
        await File.WriteAllTextAsync(path, "Local content");
        await Catalog.SaveAsync(new LibraryEntry("Guides", [path], null), null, default);
        int resets = 0;
        var editor = new LibraryViewModel(Catalog, Skills, Loader, Inputs, "Guides", _ => ++resets > 0)
        {
            Confirm = _ => true
        };
        await editor.InitializeAsync();
        editor.Name = "Revised";
        using (File.Open(CatalogPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await editor.Activate.ExecuteAsync();
            Assert.NotEmpty(editor.Message);
            Assert.Equal(0, resets);
            Assert.Equal("Guides", Assert.Single(Catalog.Read()).Name);
        }
        await editor.Activate.ExecuteAsync();
        Assert.Equal(1, resets);
        Assert.Equal("Revised", Assert.Single(Catalog.Read()).Name);
        Assert.Equal(new[] { path, CatalogPath, CatalogPath + ".lock" }.Order(),
            _root.GetFiles().Select(file => file.FullName).Order());
    }

    [Fact]
    public async Task EditingALegacySelectionPreservesTheOriginalDocumentSnapshotAsync()
    {
        var path = Path.Combine(_root.FullName, "old.md");
        File.WriteAllText(CatalogPath, System.Text.Json.JsonSerializer.Serialize(new[]
        {
            new { Name = "History", Documents = new[] { path }, Skill = (string?)null }
        }));
        var editor = new LibraryViewModel(Catalog, Skills, Loader, Inputs, "History", _ => true);
        await editor.InitializeAsync();
        var original = Assert.Single(editor.Entries);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)editor.Files)[0] = "changed");
        await editor.RemoveFile.ExecuteAsync(path);
        Assert.Empty(editor.Files);
        Assert.Equal(path, Assert.Single(original.Documents));
        Assert.Equal(path, Assert.Single(Assert.Single(Catalog.Read()).Documents));
    }

    public void Dispose() => _root.Delete(true);

    private string CatalogPath => Path.Combine(_root.FullName, "catalog.json");
    private static SimpleAgent.Abstractions.IAttachmentLoader Loader =>
        SimpleAgent.Hosting.AgentHost.StandaloneAttachments;
    private static IDesktopInputLoader Inputs => DesktopFixture.Inputs;
    private static ISkillLoader Skills => SkillFixture.Loader;
    private LibraryCatalog Catalog => new(CatalogPath);
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
}
