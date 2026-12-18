using System.IO;
using Microsoft.Data.Sqlite;
using SimpleAgent.Hosting;
using SimpleAgent.Models.Runs;
using Xunit;

namespace SealBot.Tests;

public sealed class ChatInputTests : IDisposable
{
    [Fact]
    public async Task ReopensOriginalBytesAndModeAfterSourceDeletionAsync()
    {
        var path = Path.Combine(_root.FullName, "sample.txt");
        File.WriteAllText(path, "original");
        var store = ChatArchive.Open(_root.FullName);
        var first = new ChatFixture { Mode = ResearchMode.Workflow };
        await using (var model = first.CreateModel(new DesktopFixture { Files = [path] }, store, _root.FullName))
        {
            await model.History.InitializeAsync();
            model.History.Confirm += _ => true;
            await model.Attach.ExecuteAsync();
            model.Draft = "Summarize";
            await model.Send.ExecuteAsync();
            File.Delete(path);
            model.Draft = "Again";
            await model.Send.ExecuteAsync();
        }
        var session = new ChatFixture();
        await using var reopened = session.CreateModel(new DesktopFixture(), ChatArchive.Open(_root.FullName),
            _root.FullName);
        await reopened.History.InitializeAsync();
        await reopened.ShowHistory.ExecuteAsync();
        reopened.History.Selected = Assert.Single(reopened.History.Items);
        await reopened.History.Open.ExecuteAsync();
        Assert.Equal(ResearchMode.Workflow, session.Mode);
        var file = Assert.Single(session.LocalFiles);
        Assert.Equal("sample.txt", file.Name);
        Assert.Equal("original", (await session.Inputs.DecodeAsync(file, session.Attachments, default)).Content);
        Assert.DoesNotContain(path, session.Restored);
        Assert.Equal(1L, Scalar("SELECT count(*) FROM blobs"));
        Assert.Equal(2L, Scalar("SELECT count(*) FROM links"));
        var chat = reopened.History.Active!;
        var foreign = new ProviderIdentity("another", "model");
        var copy = store.Copy(session.ApiIdentity, foreign, chat);
        Assert.Empty(store.Read(foreign, copy).Turns[^1].Files);
        store.Delete(session.ApiIdentity, chat);
        Assert.Equal(0L, Scalar("SELECT count(*) FROM blobs"));
    }

    [Fact]
    public async Task RefusalAndTemporaryChatDoNotPersistFileDataAsync()
    {
        var path = Path.Combine(_root.FullName, "private.txt");
        File.WriteAllText(path, "never saved");
        var session = new ChatFixture();
        var store = ChatArchive.Open(_root.FullName);
        await using var model = session.CreateModel(new DesktopFixture { Files = [path] }, store, _root.FullName);
        await model.History.InitializeAsync();
        int prompts = 0;
        model.History.Confirm += _ => ++prompts > 1;
        await model.Attach.ExecuteAsync();
        model.Draft = "Normal";
        await model.Send.ExecuteAsync();
        await model.History.StartTemporary.ExecuteAsync();
        await model.Attach.ExecuteAsync();
        model.Draft = "Temporary";
        await model.Send.ExecuteAsync();
        Assert.Equal(1, prompts);
        Assert.Single(store.List(session.ApiIdentity, false, ""));
        Assert.Equal(0L, Scalar("SELECT count(*) FROM blobs"));
    }

    [Fact]
    public void ReattachingAnOriginalRepairsAllReferencesForOnlyThatOwner()
    {
        var store = ChatArchive.Open(_root.FullName);
        var owner = new ProviderIdentity("responses", "model");
        var other = new ProviderIdentity("other", "model");
        var file = new ChatFile("sample.txt", "original"u8.ToArray());
        var turn = new ChatExchange("Before", "Saved", [], owner.Model)
        {
            Files = [file],
            Settings = ChatSettings.Capture(ResearchMode.Single, null, [file])
        };
        var first = store.Append(owner, null, turn);
        var foreign = store.Append(other, null, turn);
        Scalar("UPDATE blobs SET data=X'03'; SELECT 1");
        Assert.True(store.Read(owner, first).FilesUnavailable);
        var second = store.Append(owner, null, turn);
        foreach (var header in new[] { first, second })
        {
            var saved = store.Read(owner, header);
            Assert.False(saved.FilesUnavailable);
            Assert.Equal(file.CopyBytes(), Assert.Single(saved.Turns[0].Files).CopyBytes());
        }
        Assert.True(store.Read(other, foreign).FilesUnavailable);
        Assert.Equal(2L, Scalar("SELECT count(*) FROM blobs"));
    }

    [Theory]
    [InlineData("UPDATE blobs SET data=X'03'; SELECT 1")]
    [InlineData("UPDATE blobs SET data='bad'; SELECT 1")]
    [InlineData("UPDATE blobs SET data=123; SELECT 1")]
    public async Task UpgradesPreviousHistoryAndIsolatesDamagedFilesAsync(string damage)
    {
        var store = ChatArchive.Open(_root.FullName);
        var owner = new ProviderIdentity("responses", "model");
        var turn = new ChatExchange("Before", "Upgrade", [], owner.Model);
        var old = store.Append(owner, null, turn);
        Scalar("DROP TABLE links; DROP TABLE blobs; DROP TABLE inputs; PRAGMA user_version=1; SELECT 1");
        Assert.Equal("Upgrade", Assert.Single(store.Read(owner, old).Turns).Answer);
        Assert.Equal(2L, Scalar("PRAGMA user_version"));
        var file = new ChatFile("sample.txt", [1]);
        var updated = store.Append(owner, old, turn with
        {
            Files = [file],
            Settings = ChatSettings.Capture(ResearchMode.Single, null, [file])
        });
        Scalar(damage);
        var text = store.Read(owner, updated);
        Assert.True(text.FilesUnavailable);
        Assert.Empty(text.Turns[^1].Files);
        Assert.Equal("Upgrade", text.Turns[^1].Answer);
        string path = Path.Combine(_root.FullName, "recovered.md");
        store.Export(owner, updated, path);
        Assert.Contains("Upgrade", File.ReadAllText(path));
        var target = new ProviderIdentity("another", "model");
        var copy = store.Copy(owner, target, updated);
        Assert.Null(store.Read(target, copy).Turns[^1].Settings);
        var session = new ChatFixture();
        await using var model = session.CreateModel(new DesktopFixture(), store, _root.FullName);
        await model.History.InitializeAsync();
        model.History.Selected = updated;
        model.History.Confirm += _ => true;
        await model.History.Open.ExecuteAsync();
        var transcript = model.Transcript.Entries.OfType<ChatMessage>();
        Assert.Contains(transcript, entry => entry.Text.Contains("missing or damaged", StringComparison.Ordinal));
        await model.Regenerate.ExecuteAsync(transcript.Last(entry => entry.Kind == MessageKind.Answer));
        Assert.Empty(session.Requests);
        Assert.Empty(session.LocalFiles);
        Assert.Equal("Before", model.Draft);
        Assert.Throws<InvalidDataException>(() => new ChatFile("../unsafe.txt", []));
        Assert.Throws<InvalidOperationException>(() => store.ForgetFiles(owner, old));
        store.ForgetFiles(owner, updated);
        var recovered = store.Read(owner, Assert.Single(store.List(owner, false, "")));
        Assert.Empty(recovered.Turns[^1].Files);
        Assert.Empty(recovered.Turns[^1].Settings!.Names);
        Assert.Equal(2, recovered.Turns.Length);
    }

    [Theory]
    [InlineData("UPDATE inputs SET settings='null'; SELECT 1")]
    [InlineData("UPDATE inputs SET settings=X'01'; SELECT 1")]
    [InlineData("UPDATE inputs SET settings='{'; SELECT 1")]
    [InlineData("UPDATE inputs SET settings='{}'; SELECT 1")]
    [InlineData("UPDATE inputs SET settings=json_set(settings,'$.Names[0]',''); SELECT 1")]
    public async Task BrokenInputMetadataBlocksAutomaticResendAsync(string damage)
    {
        var store = ChatArchive.Open(_root.FullName);
        var session = new ChatFixture();
        var owner = session.ApiIdentity;
        var file = new ChatFile("sample.txt", [1]);
        var first = store.Append(owner, null, new ChatExchange("Inspect file", "Saved", [], owner.Model)
        {
            Files = [file],
            Settings = ChatSettings.Capture(ResearchMode.Single, null, [file])
        });
        Scalar(damage);
        var saved = store.Read(owner, first);
        Assert.True(saved.FilesUnavailable);
        Assert.Empty(saved.Turns[0].Files);
        await using var model = session.CreateModel(new DesktopFixture(), store, _root.FullName);
        await model.History.InitializeAsync();
        model.History.Selected = first;
        model.History.Confirm += _ => true;
        await model.History.Open.ExecuteAsync();
        var answer = model.Transcript.Entries.OfType<ChatMessage>().Last(entry => entry.Kind == MessageKind.Answer);
        await model.Regenerate.ExecuteAsync(answer);
        Assert.Empty(session.Requests);
        Assert.Equal("Inspect file", model.Draft);
    }

    [Theory]
    [InlineData("'{'")]
    [InlineData("'null'")]
    [InlineData("X'01'")]
    [InlineData("json_set(settings,'$.Names[0]','../bad')")]
    public void DamagedPastInputsDoNotBlockTheLatestTurnOrCleanup(string invalid)
    {
        var store = ChatArchive.Open(_root.FullName);
        var owner = new ChatFixture().ApiIdentity;
        var file = new ChatFile("sample.txt", [1]);
        var turn = new ChatExchange("Inspect file", "First answer", [], owner.Model)
        {
            Files = [file],
            Settings = ChatSettings.Capture(ResearchMode.Single, null, [file])
        };
        var first = store.Append(owner, null, turn);
        var current = store.Append(owner, first, turn with { Answer = "Latest answer" });
        var other = store.Append(owner, null, turn);
        Scalar($"UPDATE inputs SET settings={invalid} WHERE turn=(SELECT min(turn) FROM inputs); SELECT 1");
        var saved = store.Read(owner, current);
        Assert.Equal("First answer", saved.Turns[0].Answer);
        Assert.False(saved.FilesUnavailable);
        Assert.Single(saved.Turns[^1].Files);
        Assert.True(store.Read(owner, current, 1).FilesUnavailable);
        store.ForgetFiles(owner, current);
        var updated = store.List(owner, false, "").Single(item => item.Id == current.Id);
        var clean = store.Read(owner, updated);
        Assert.Equal(2, clean.Turns.Length);
        Assert.Empty(clean.Turns[^1].Files);
        Assert.Equal(ResearchMode.Single, clean.Turns[^1].Settings!.Mode);
        Assert.Single(store.Read(owner, other).Turns[^1].Files);
        Assert.Equal(1L, Scalar("SELECT count(*) FROM links"));
    }

    [Fact]
    public async Task LibraryRequiresMatchingCatalogAndReviewedSkillAsync()
    {
        string path = Path.Combine(_root.FullName, "policy.txt");
        File.WriteAllText(path, "policy");
        ILibraryCatalog catalog = new LibraryCatalog(Path.Combine(_root.FullName, "entries.json"));
        var entry = new LibraryEntry("Policy", [path], null);
        var session = new ChatFixture();
        var library = await session.Inputs.OpenAsync(entry, null, session.Skills, session.Attachments, default);
        var settings = ChatSettings.Capture(ResearchMode.Auto, library, []);
        IChatLibraryRestorer restorer = new ChatLibraryRestorer(catalog);
        Assert.Null(await restorer.RestoreAsync(settings, session, default));
        await catalog.SaveAsync(entry, null, default);
        Assert.NotNull(await restorer.RestoreAsync(settings, session, default));
        var changed = settings with { Fingerprint = "changed" };
        Assert.Null(await restorer.RestoreAsync(changed, session, default));
        File.Delete(path);
        Assert.Null(await restorer.RestoreAsync(settings, session, default));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(50)]
    public void LongChatKeepsOriginalGoalAndRecentExchangesWithinBudget(int count)
    {
        var header = new ChatHeader(Guid.NewGuid(), "Report", "m", DateTimeOffset.UtcNow, false, false, 1);
        var chat = new SavedChat(header, [.. Enumerable.Range(1, count)
            .Select(i => new ChatExchange($"Goal {i}.", new string(i % 2 == 0 ? '"' : 'a', 5000), [], "m"))]);
        string context = chat.Context();
        Assert.Contains("Goal 1.", context);
        Assert.Contains($"Goal {count}.", context);
        Assert.InRange(context.Length, 1, 12000);
        var lines = context.Split(Environment.NewLine);
        Assert.Contains("Goal 1.", lines.First());
        Assert.Contains($"Goal {count}.", lines.Last());
        Assert.Single(lines, line => line.Contains("Goal 1.", StringComparison.Ordinal));
    }

    [Fact]
    public void FitsShortExchangesWithoutDuplicatingTheGoal()
    {
        var header = new ChatHeader(Guid.NewGuid(), "Report", "m", DateTimeOffset.UtcNow, false, false, 1);
        var chat = new SavedChat(header, [new ChatExchange("Start", "First", [], "m"),
            new ChatExchange("Next", "Second", [], "m")]);
        var context = chat.Context();
        Assert.DoesNotContain("earlierQuestion", context);
        Assert.Equal(2, context.Split(Environment.NewLine).Length);
    }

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

    public void Dispose() => _root.Delete(true);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
}
