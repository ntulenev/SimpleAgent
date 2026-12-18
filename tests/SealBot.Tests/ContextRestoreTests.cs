using System.IO;
using Microsoft.Data.Sqlite;
using SimpleAgent.Hosting;
using Xunit;

namespace SealBot.Tests;

public sealed class ContextRestoreTests : IDisposable
{
    [Fact]
    public async Task ReopenRebuildsPinnedTextAndPreviewMakesNoRequestAsync()
    {
        var store = ChatArchive.Open(_root.FullName);
        var session = new ChatFixture();
        await using (var model = session.CreateModel(new DesktopFixture(), store, _root.FullName))
        {
            await model.History.InitializeAsync();
            for (int i = 1; i <= 8; i++)
            {
                model.Draft = $"Question {i}";
                await model.Send.ExecuteAsync();
            }
            await model.TogglePin.ExecuteAsync(model.ContextItems[1]);
            Assert.True(model.ContextItems[1].Pinned);
        }
        var fresh = new ChatFixture();
        await using var opened = fresh.CreateModel(new DesktopFixture(), store, _root.FullName);
        await opened.History.InitializeAsync();
        await opened.ShowHistory.ExecuteAsync();
        opened.History.Selected = Assert.Single(opened.History.Items);
        await opened.History.Open.ExecuteAsync();
        Assert.True(opened.ContextItems[1].Pinned);
        Assert.Equal(session.Restored, fresh.Restored);
        opened.Draft = "Continue the report";
        await opened.Inspect.ExecuteAsync();
        Assert.Contains("Question 2", opened.Inspection);
        Assert.Contains(opened.Draft, opened.Inspection);
        Assert.Empty(fresh.Requests);
        await opened.Send.ExecuteAsync();
        Assert.Single(fresh.Requests);
        await opened.NewChat.ExecuteAsync();
        Assert.Empty(opened.ContextItems);
        Assert.Empty(opened.Inspection);
    }

    [Fact]
    public void MigrationRejectsStaleAndForeignWritesAndDropsPinsOutsidePrefix()
    {
        var store = ChatArchive.Open(_root.FullName);
        var owner = new ProviderIdentity("responses", "model");
        var other = new ProviderIdentity("different", "model");
        var first = store.Append(owner, null, new ChatExchange("Start", "One", [], owner.Model));
        var last = store.Append(owner, first, new ChatExchange("Later", "Two", [], owner.Model));
        Execute("DROP TABLE chat_context; PRAGMA user_version=2");
        Assert.Empty(store.Read(owner, last).Selection.Pins);
        var selection = new ChatSelection(2, [1, 2]);
        var current = store.SelectContext(owner, last, selection);
        Assert.Throws<InvalidOperationException>(() => store.SelectContext(owner, last, selection));
        Assert.Throws<InvalidOperationException>(() => store.SelectContext(other, current, selection));
        var prefix = store.Read(owner, current, 1);
        Assert.Equal(1, Assert.Single(prefix.Selection.Pins));
        Assert.DoesNotContain("Later", prefix.Context());
        var copy = store.Copy(owner, other, current);
        Assert.Empty(store.Read(other, copy).Selection.Pins);
        Execute("UPDATE chat_context SET pins='[0]'");
        var damaged = store.Read(owner, current);
        Assert.True(damaged.ContextUnavailable);
        Assert.Empty(damaged.Selection.Pins);
        Assert.Equal(2, damaged.Turns.Length);
    }

    private void Execute(string statement)
    {
        using var database = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_root.FullName, "history-v1.sqlite"),
            Pooling = false
        }.ConnectionString);
        database.Open();
        using var command = database.CreateCommand();
        command.CommandText = statement;
        command.ExecuteNonQuery();
    }

    public void Dispose() => _root.Delete(true);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
}
