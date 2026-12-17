using System.IO;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;
using Xunit;

namespace SealBot.Tests;

public sealed class ChatBranchTests : IDisposable
{
    [Fact]
    public async Task BranchUsesOnlyTheSelectedPrefixAndKeepsItsOwnFileReferencesAsync()
    {
        var session = new ChatFixture();
        var owner = session.ApiIdentity;
        var store = ChatArchive.Open(_root.FullName);
        var original = Seed(store, owner);
        await using var model = session.CreateModel(new DesktopFixture(), store, _root.FullName);
        await OpenAsync(model);
        var answer = Answers(model).First();
        await model.Branch.ExecuteAsync(answer);
        Assert.Equal("New branch", model.History.Status);
        Assert.Single(store.List(owner, false, ""));
        Assert.Contains("First", session.Restored);
        Assert.DoesNotContain("Later", session.Restored);
        Assert.Equal("first.txt", Assert.Single(session.LocalFiles).Name);
        Assert.True(model.AutoMode);
        Assert.Empty(session.Requests);
        model.Draft = "Alternative";
        await model.Send.ExecuteAsync();
        var branch = model.History.Active!;
        Assert.NotEqual(original.Id, branch.Id);
        Assert.Equal("Later", store.Read(owner, original).Turns[^1].Question);
        store.Delete(owner, original);
        var saved = store.Read(owner, branch);
        Assert.Equal(["First", "Alternative"], saved.Turns.Select(turn => turn.Question));
        Assert.Equal("first.txt", Assert.Single(store.Read(owner, branch, 1).Turns[0].Files).Name);
        Assert.Single(store.List(owner, false, "First"));
    }

    [Fact]
    public async Task BranchRejectsStaleOrForeignSourcesWithoutCreatingEmptyChatsAsync()
    {
        var session = new ChatFixture();
        var owner = session.ApiIdentity;
        var store = ChatArchive.Open(_root.FullName);
        var original = Seed(store, owner);
        await using var model = session.CreateModel(new DesktopFixture(), store, _root.FullName);
        await OpenAsync(model);
        var answer = Answers(model).First();
        model.Draft = "Keep this";
        await model.Branch.ExecuteAsync(answer);
        Assert.Equal("Keep this", model.Draft);
        model.Draft = "";
        var other = new ProviderIdentity("other", "model");
        var turn = new ChatExchange("Foreign", "No", [], "model");
        var origin = new ChatOrigin(original, 1);
        Assert.Throws<InvalidOperationException>(() => store.Append(other, null, turn, origin));
        Assert.Empty(store.List(other, false, ""));
        store.Edit(owner, original, "Renamed", false, false);
        await model.Branch.ExecuteAsync(answer);
        Assert.NotEmpty(model.History.Notice);
        Assert.Equal(2, Answers(model).Count());
        Assert.Throws<InvalidOperationException>(() => store.Append(owner, null, turn, origin));
        Assert.Single(store.List(owner, false, ""));
        await model.History.StartTemporary.ExecuteAsync();
        Assert.False(model.Branch.CanExecute(answer));
    }

    [Theory]
    [InlineData(0, "First")]
    [InlineData(1, "Later")]
    public async Task EditRestoresQuestionInputsWithoutSendingOrReplayingItsAnswerAsync(int index, string question)
    {
        var session = new ChatFixture();
        var owner = session.ApiIdentity;
        var store = ChatArchive.Open(_root.FullName);
        var original = Seed(store, owner);
        await using var model = session.CreateModel(new DesktopFixture(), store, _root.FullName);
        await OpenAsync(model);
        await model.EditQuestion.ExecuteAsync(Answers(model).ElementAt(index));
        Assert.Equal(question, model.Draft);
        Assert.Empty(session.Requests);
        Assert.Single(store.List(owner, false, ""));
        Assert.Equal(index, model.History.Count);
        if (index == 0)
        {
            Assert.Null(session.Restored);
            Assert.Equal("first.txt", Assert.Single(session.LocalFiles).Name);
            Assert.True(model.AutoMode);
        }
        else
        {
            Assert.Contains("Earlier", session.Restored);
            Assert.DoesNotContain("Later", session.Restored);
            Assert.DoesNotContain("Last", session.Restored);
            Assert.Empty(session.LocalFiles);
            Assert.True(model.SingleMode);
        }
        model.Draft = "Revised question";
        await model.Send.ExecuteAsync();
        Assert.Equal("Revised question", Assert.Single(session.Requests).Text);
        var branch = store.Read(owner, model.History.Active!);
        Assert.Equal(index + 1, branch.Turns.Length);
        Assert.Equal("Revised question", branch.Turns[^1].Question);
        Assert.Equal(question, store.Read(owner, original).Turns[index].Question);
        Assert.NotEqual(original.Id, branch.Header.Id);
    }

    [Fact]
    public async Task FirstQuestionEditChecksForConcurrentDeletionBeforeSavingAsync()
    {
        var session = new ChatFixture();
        var owner = session.ApiIdentity;
        var store = ChatArchive.Open(_root.FullName);
        var original = Seed(store, owner);
        await using var model = session.CreateModel(new DesktopFixture(), store, _root.FullName);
        await OpenAsync(model);
        await model.EditQuestion.ExecuteAsync(Answers(model).First());
        store.Delete(owner, original);
        await model.Send.ExecuteAsync();
        Assert.True(model.History.SaveFailed);
        Assert.Empty(store.List(owner, false, ""));
    }

    [Fact]
    public async Task RegenerationRequiresConfirmationAndPreservesBothAnswersAsync()
    {
        var session = new ChatFixture();
        var owner = session.ApiIdentity;
        var store = ChatArchive.Open(_root.FullName);
        var original = Seed(store, owner);
        await using var model = session.CreateModel(new DesktopFixture(), store, _root.FullName);
        await OpenAsync(model);
        var last = Answers(model).Last();
        bool approved = false;
        model.History.Confirm += _ => approved;
        model.Draft = "Unsent";
        await model.Regenerate.ExecuteAsync(last);
        Assert.Equal("Unsent", model.Draft);
        Assert.Empty(session.Requests);
        approved = true;
        await model.Regenerate.ExecuteAsync(last);
        Assert.Equal("Later", Assert.Single(session.Requests).Text);
        Assert.Contains("Earlier", session.Restored);
        Assert.DoesNotContain("Last", session.Restored);
        Assert.Equal("Last", store.Read(owner, original).Turns[^1].Answer);
        Assert.Equal("Done", store.Read(owner, model.History.Active!).Turns[^1].Answer);
        Assert.Equal(2, store.List(owner, false, "").Length);
        await model.Regenerate.ExecuteAsync(last);
        Assert.Single(session.Requests);
    }

    [Fact]
    public async Task MissingLibraryLeavesRegenerationAsAnUnsentDraftAsync()
    {
        var session = new ChatFixture();
        var store = ChatArchive.Open(_root.FullName);
        var owner = session.ApiIdentity;
        var original = store.Append(owner, null, new ChatExchange("Review", "Original", [], owner.Model)
        {
            Settings = new ChatSettings(ResearchMode.Single, "Policy", "unavailable", [])
        });
        var desktop = new DesktopFixture
        {
            Libraries = new LibraryCatalog(Path.Combine(_root.FullName, "empty.json"))
        };
        await using var model = session.CreateModel(desktop, store, _root.FullName);
        await OpenAsync(model);
        model.History.Confirm += _ => true;
        await model.Regenerate.ExecuteAsync(Answers(model).Single());
        Assert.Empty(session.Requests);
        Assert.Equal("Review", model.Draft);
        Assert.Equal(original, Assert.Single(store.List(owner, false, "")));
    }

    [Fact]
    public async Task StoppingRegenerationLeavesTheSourceAndNoPartialCopyAsync()
    {
        var session = new ChatFixture { Clarify = true };
        var store = ChatArchive.Open(_root.FullName);
        var owner = session.ApiIdentity;
        var original = Seed(store, owner);
        await using var model = session.CreateModel(new DesktopFixture(), store, _root.FullName);
        await OpenAsync(model);
        model.History.Confirm += _ => true;
        var run = model.Regenerate.ExecuteAsync(Answers(model).First());
        var deadline = TimeSpan.FromSeconds(10);
        await session.Asked.Task.WaitAsync(deadline);
        Assert.False(model.Regenerate.CanExecute(null));
        Assert.Equal("first.txt", Assert.Single(session.LocalFiles).Name);
        await model.Stop.ExecuteAsync();
        await run.WaitAsync(deadline);
        Assert.Equal(original, Assert.Single(store.List(owner, false, "")));
        Assert.True(model.Idle);
    }

    private static ChatHeader Seed(IChatArchive store, ProviderIdentity owner)
    {
        var file = new ChatFile("first.txt", "original"u8.ToArray());
        var header = store.Append(owner, null, new ChatExchange("First", "Earlier", ["source"], owner.Model)
        {
            Files = [file],
            Settings = ChatSettings.Capture(ResearchMode.Auto, null, [file])
        });
        return store.Append(owner, header, new ChatExchange("Later", "Last", [], owner.Model)
        {
            Settings = ChatSettings.Capture(ResearchMode.Single, null, [])
        });
    }

    private static async Task OpenAsync(ConversationViewModel model)
    {
        await model.History.InitializeAsync();
        await model.ShowHistory.ExecuteAsync();
        model.History.Selected = Assert.Single(model.History.Items);
        await model.History.Open.ExecuteAsync();
    }

    private static IEnumerable<ChatMessage> Answers(ConversationViewModel model) =>
        model.Transcript.Entries.OfType<ChatMessage>().Where(message => message.Kind == MessageKind.Answer);

    public void Dispose() => _root.Delete(true);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
}
