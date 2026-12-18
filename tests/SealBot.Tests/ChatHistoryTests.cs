using System.IO;
using SimpleAgent.Hosting;
using Xunit;

namespace SealBot.Tests;

public sealed class ChatHistoryTests : IDisposable
{
    [Fact]
    public void ReopensAndSearchesUnicodeTitlesQuestionsAndFinalAnswers()
    {
        var archive = ChatArchive.Open(_root.FullName);
        var owner = new ProviderIdentity("responses", "model");
        var first = archive.Append(owner, null, new ChatExchange("Анализ расходов", "Итого сорок", [], owner.Model));
        var second = archive.Append(owner, first, new ChatExchange("Why?", "Reviewed", ["Document · url"], "v2"));
        var saved = archive.Edit(owner, second, "Новый отчёт", true, false);
        archive = ChatArchive.Open(_root.FullName);
        foreach (var query in new[] { "НОВЫЙ", "расход", "сорок", "review", "why reviewed" })
        {
            Assert.Equal(saved, Assert.Single(archive.List(owner, false, query)));
        }
        Assert.Empty(archive.List(owner, false, "\" OR invisible*"));
        Assert.Empty(archive.List(owner, false, "unlikely"));
        var history = archive.Read(owner, saved);
        Assert.Equal(2, history.Turns.Length);
        Assert.Equal("Reviewed", history.Turns[1].Answer);
        Assert.Equal("v2", history.Turns[1].Model);
        Assert.Equal("Document · url", Assert.Single(history.Turns[1].Sources));
        Assert.DoesNotContain("Document · url", history.Context());
        Assert.Contains("Reviewed", history.Context());
        var path = Path.Combine(_root.FullName, "example.md");
        archive.Export(owner, saved, path);
        Assert.Contains("Document · url", File.ReadAllText(path));
        Assert.Throws<IOException>(() => archive.Export(owner, saved, path));
        Assert.Throws<ArgumentException>(() => archive.Export(owner, saved, path + ".exe"));
    }

    [Fact]
    public void DifferentAccountsAndEndpointsCannotReadOrChangeTheOriginal()
    {
        var store = ChatArchive.Open(_root.FullName);
        var owner = ProviderIdentity.Codex("m", ProviderIdentity.AccountKey("alpha"));
        var turn = new ChatExchange("Question", "Answer", [], owner.Model);
        var original = store.Append(owner, null, turn);
        var api = new ProviderIdentity("responses", "m");
        foreach (var foreign in new[] { ProviderIdentity.Codex("m", ProviderIdentity.AccountKey("beta")),
            api, new ProviderIdentity("https://example.test/", "m") })
        {
            Assert.Empty(store.List(foreign, false, "Answer"));
            Assert.Throws<InvalidOperationException>(() => store.Read(foreign, original));
            Assert.Throws<InvalidOperationException>(() => store.Append(foreign, original, turn));
            Assert.Throws<InvalidOperationException>(() => store.Delete(foreign, original));
        }
        Assert.Throws<InvalidOperationException>(() => store.List(ProviderIdentity.Codex("m", null), false, ""));
        var copy = store.Copy(owner, api, original);
        Assert.NotEqual(original.Id, copy.Id);
        Assert.Equal(turn.Answer, Assert.Single(store.Read(api, copy).Turns).Answer);
        store.Delete(api, copy);
        Assert.Empty(store.List(api, false, "Answer"));
        Assert.Single(store.Read(owner, original).Turns);
    }

    [Fact]
    public void StaleWindowsCannotOverwriteOrResurrectAnEditedChat()
    {
        var store = ChatArchive.Open(_root.FullName);
        var owner = new ProviderIdentity("responses", "m");
        var turn = new ChatExchange("Question", "Answer", [], owner.Model);
        var first = store.Append(owner, null, turn);
        var pinned = store.Edit(owner, first, "renamed", true, false);
        store.Append(owner, null, turn);
        Assert.Equal(pinned, store.List(owner, false, "")[0]);
        Assert.Throws<InvalidOperationException>(() => store.Append(owner, first, turn));
        var archived = store.Edit(owner, pinned, pinned.Title, false, true);
        Assert.Equal(archived, Assert.Single(store.List(owner, true, "")));
        Assert.Throws<InvalidOperationException>(() => store.Delete(owner, pinned));
        var restored = store.Edit(owner, archived, archived.Title, false, false);
        store.Delete(owner, restored);
        Assert.Throws<InvalidOperationException>(() => store.Append(owner, restored, turn));
        Assert.Empty(store.List(owner, false, "renamed"));
    }

    [Theory]
    [InlineData("pin")]
    [InlineData("archive")]
    [InlineData("rename")]
    public async Task MetadataChangesCannotAdvanceAStaleTranscriptAsync(string action)
    {
        var store = ChatArchive.Open(_root.FullName);
        var session = new ChatFixture();
        var owner = session.ApiIdentity;
        var original = store.Append(owner, null, new ChatExchange("Original", "First", [], owner.Model));
        await using var model = Create(session, store);
        var history = model.History;
        await history.InitializeAsync();
        history.Selected = original;
        await history.Open.ExecuteAsync();
        var latest = store.Append(owner, original, new ChatExchange("External", "Second", [], owner.Model));
        await model.ShowHistory.ExecuteAsync();
        Assert.Equal(latest, history.Selected);
        history.Title = "Rename";
        var command = action switch
        {
            "pin" => history.Pin,
            "archive" => history.Archive,
            _ => history.Rename
        };
        await command.ExecuteAsync();
        Assert.Contains("Reopen", history.Notice);
        Assert.Equal(original, history.Active);
        Assert.Equal(1, history.Count);
        Assert.Equal(latest, Assert.Single(store.List(owner, false, "")));
        await history.Open.ExecuteAsync();
        history.Selected = latest;
        await history.Pin.ExecuteAsync();
        Assert.True(history.Active!.Pinned);
        model.Draft = "Local";
        await model.Send.ExecuteAsync();
        var last = model.Transcript.Entries.OfType<ChatMessage>().Last(message => message.Position.HasValue);
        await model.EditQuestion.ExecuteAsync(last);
        Assert.Equal("Local", model.Draft);
    }

    [Fact]
    public async Task SwitchesChatsWithoutCarryingOverAttachmentsOrTemporaryTurnsAsync()
    {
        var session = new ChatFixture { Sources = ["Local source"] };
        var store = ChatArchive.Open(_root.FullName);
        await using var model = Create(session, store);
        await model.History.InitializeAsync();
        model.Draft = "First chat";
        await model.Send.ExecuteAsync();
        await model.NewChat.ExecuteAsync();
        model.Draft = "Second chat";
        await model.Send.ExecuteAsync();
        await model.ShowHistory.ExecuteAsync();
        var history = model.History;
        Assert.Equal(2, history.Items.Length);
        history.Selected = history.Items.Single(chat => chat.Title == "First chat");
        history.Title = "Saved";
        await history.Rename.ExecuteAsync();
        await history.Pin.ExecuteAsync();
        Assert.True(history.Selected?.Pinned);
        await history.Open.ExecuteAsync();
        Assert.Contains("First chat", session.Restored);
        Assert.DoesNotContain("Second chat", session.Restored);
        Assert.Empty(model.Files);
        Assert.Contains(model.Transcript.Entries.OfType<ChatMessage>(), message => message.Text == "Local source");
        model.Draft = "Follow-up";
        await model.Send.ExecuteAsync();
        await model.ShowHistory.ExecuteAsync();
        Assert.Equal("Saved", history.Selected?.Title);
        Assert.Equal(2, store.Read(session.ApiIdentity, history.Selected!).Turns.Length);
        await history.StartTemporary.ExecuteAsync();
        Assert.True(history.Temporary);
        Assert.Null(session.Restored);
        model.Draft = "Temporary question";
        await model.Send.ExecuteAsync();
        Assert.Empty(store.List(session.ApiIdentity, false, "temporary"));
        await model.NewChat.ExecuteAsync();
        Assert.False(history.Temporary);
    }

    [Fact]
    public async Task TurningOffHistorySurvivesRestartAndKeepsExistingRowsAsync()
    {
        var store = ChatArchive.Open(_root.FullName);
        var session = new ChatFixture();
        await using (var first = Create(session, store))
        {
            await first.History.InitializeAsync();
            first.Draft = "Saved";
            await first.Send.ExecuteAsync();
            first.History.Confirm += _ => true;
            await first.History.ChangeSaving.ExecuteAsync();
            Assert.False(first.History.Saving);
        }
        await using var reopened = Create(new ChatFixture(), ChatArchive.Open(_root.FullName));
        await reopened.History.InitializeAsync();
        Assert.False(reopened.History.Saving);
        reopened.Draft = "Not retained";
        await reopened.Send.ExecuteAsync();
        Assert.Equal("Saved", Assert.Single(store.List(session.ApiIdentity, false, "")).Title);
    }

    [Fact]
    public void RestoredContextIsBoundedEvenForLongEscapedMessages()
    {
        var header = new ChatHeader(Guid.NewGuid(), "Report", "m", DateTimeOffset.UtcNow, false, false, 1);
        var latest = new ChatExchange("Вопрос", "Ответ" + new string('"', 30000), ["private"], "m");
        var saved = new SavedChat(header, [latest]);
        var context = saved.Context();
        Assert.InRange(context.Length, 1, 12000);
        using var json = System.Text.Json.JsonDocument.Parse(context);
        Assert.Equal("Вопрос", json.RootElement.GetProperty("question").GetString());
        Assert.StartsWith("Ответ", json.RootElement.GetProperty("answer").GetString());
        Assert.DoesNotContain("private", context);
    }

    [Fact]
    public async Task CopyAndDeleteRequireExplicitConfirmationAsync()
    {
        var store = ChatArchive.Open(_root.FullName);
        var api = new ProviderIdentity("responses", "model");
        var codex = ProviderIdentity.Codex(null, ProviderIdentity.AccountKey("owner"));
        store.Append(api, null, new ChatExchange("Sample", "Done", [], api.Model));
        var history = new HistoryViewModel(store, other => other ? codex : api,
            (_, _) => Task.CompletedTask, () => { }, () => false);
        bool approved = false;
        history.Confirm += _ => approved;
        await history.InitializeAsync();
        await history.ToggleAsync();
        history.Selected = Assert.Single(history.Items);
        await history.Copy.ExecuteAsync();
        await history.Delete.ExecuteAsync();
        Assert.Empty(store.List(codex, false, ""));
        Assert.Single(store.List(api, false, ""));
        approved = true;
        await history.Copy.ExecuteAsync();
        await history.Delete.ExecuteAsync();
        Assert.Single(store.List(codex, false, ""));
        Assert.Empty(store.List(api, false, ""));
    }

    [Fact]
    public async Task DisabledSavingInAnotherWindowDoesNotLoseTheVisibleAnswerAsync()
    {
        var store = ChatArchive.Open(_root.FullName);
        var session = new ChatFixture();
        await using var model = Create(session, store);
        await model.History.InitializeAsync();
        ChatArchive.Open(_root.FullName).Enabled = false;
        model.Draft = "Do not retain this";
        await model.Send.ExecuteAsync();
        var transcript = model.Transcript.Entries.OfType<ChatMessage>();
        Assert.Contains(transcript, message => message.Kind == MessageKind.Answer && message.Text == "Done");
        Assert.Contains(transcript, message => message.Kind == MessageKind.Error);
        Assert.Empty(store.List(session.ApiIdentity, false, ""));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ReplacingAChatProtectsUnsentInputAsync(bool hasText, bool hasFile)
    {
        var store = ChatArchive.Open(_root.FullName);
        var session = new ChatFixture();
        var header = store.Append(session.ApiIdentity, null, new ChatExchange("Old", "Saved", [], "m"));
        var desktop = new DesktopFixture { Files = ["draft.csv"] };
        await using var model = session.CreateModel(desktop, store, _root.FullName);
        await model.History.InitializeAsync();
        string draft = hasText ? "Unsent" : "";
        model.Draft = draft;
        if (hasFile)
        {
            await model.Attach.ExecuteAsync();
        }
        await model.ShowHistory.ExecuteAsync();
        var history = model.History;
        history.Selected = header;
        bool approved = false;
        history.Confirm += _ => approved;
        await history.Open.ExecuteAsync();
        await model.NewChat.ExecuteAsync();
        Assert.Equal(0, session.Resets);
        await history.StartTemporary.ExecuteAsync();
        Assert.Null(history.Active);
        Assert.True(history.Visible);
        Assert.False(history.Temporary);
        Assert.Equal(draft, model.Draft);
        Assert.Equal(hasFile, model.Files.Count > 0);
        approved = true;
        await history.Open.ExecuteAsync();
        Assert.Equal(header, history.Active);
        Assert.Empty(model.Draft);
        Assert.Empty(model.Files);
        model.Draft = "Discard me";
        await model.NewChat.ExecuteAsync();
        Assert.Empty(model.Draft);
        Assert.Equal(1, session.Resets);
    }

    [Fact]
    public async Task ClosingDrainsLibraryReadsWithoutApplyingTheResultAsync()
    {
        var store = ChatArchive.Open(_root.FullName);
        var session = new ChatFixture();
        var delayed = new DelayedCatalog();
        var desktop = new DesktopFixture { Libraries = delayed };
        var model = session.CreateModel(desktop, store, _root.FullName);
        var history = model.History;
        await history.InitializeAsync();
        history.Confirm += _ => true;
        history.Selected = store.Append(session.ApiIdentity, null, new ChatExchange("Old", "Saved", [], "m")
        {
            Settings = new ChatSettings(SimpleAgent.Models.Runs.ResearchMode.Auto, "Policy", "stub", [])
        });
        var open = history.Open.ExecuteAsync();
        await delayed.Started.Task.WaitAsync(DelayedCatalog.TimeoutLimit);
        var close = model.DisposeAsync().AsTask();
        try
        {
            Assert.False(close.IsCompleted);
            Assert.Equal(0, session.Disposals);
        }
        finally
        {
            delayed.Resume.TrySetResult();
            await Task.WhenAll(open, close).WaitAsync(DelayedCatalog.TimeoutLimit);
        }
        Assert.Equal(1, session.Disposals);
        Assert.Null(session.Restored);
        Assert.Null(history.Active);
        Assert.False(history.Working);
        Assert.False(history.Open.CanExecute(null));
    }

    private ConversationViewModel Create(ChatFixture session, IChatArchive archive) =>
        session.CreateModel(new DesktopFixture(), archive, _root.FullName);

    public void Dispose() => _root.Delete(true);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
}
