using SimpleAgent.Mcp;
using SimpleAgent.Models.Runs;
using Xunit;

namespace SealBot.Tests;

public sealed class ChatSessionCleanupTests : IChatFeedback
{
    [Fact]
    public async Task RepeatedNewChatsKeepOneMcpConnectionUntilShutdownAsync()
    {
        var tools = new ToolSessionFixture("research");
        var chat = new ChatSession(this, DesktopFixture.Inputs, (_, _) => Task.FromResult<IMcpSession>(tools));
        await chat.ConnectAsync("local", default);
        for (int i = 0; i < 50; i++)
        {
            chat.ResetConversation();
            Assert.Same(tools.ServerTools, chat.Servers);
        }
        Assert.Equal(0, tools.Disposals);
        await chat.DisposeAsync();
        await chat.DisposeAsync();
        Assert.Null(chat.Servers);
        Assert.Equal(1, tools.Disposals);
    }

    [Fact]
    public async Task DiscoveryFailureKeepsTheOriginalConnectionAsync()
    {
        var first = new ToolSessionFixture("first");
        var failure = new InvalidOperationException("Discovery failed");
        await using (var chat = new ChatSession(this, DesktopFixture.Inputs, (path, _) => path == "first"
            ? Task.FromResult<IMcpSession>(first) : Task.FromException<IMcpSession>(failure)))
        {
            await chat.ConnectAsync("first", default);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => chat.ConnectAsync("second", default));

            Assert.Same(failure, error);
            Assert.Same(first.ServerTools, chat.Servers);
            Assert.Equal(0, first.Disposals);
        }
        Assert.Equal(1, first.Disposals);
    }

    [Fact]
    public async Task CancellationDuringHandoverClosesTheCandidateAndKeepsTheOriginalAsync()
    {
        using var cancel = new CancellationTokenSource();
        var first = new ToolSessionFixture("first");
        var second = new ToolSessionFixture("second") { CloseError = new InvalidOperationException() };
        await using var chat = new ChatSession(this, DesktopFixture.Inputs, (path, _) =>
        {
            if (path == "first")
            {
                return Task.FromResult<IMcpSession>(first);
            }

            cancel.Cancel();
            return Task.FromResult<IMcpSession>(second);
        });

        await chat.ConnectAsync("first", default);
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            chat.ConnectAsync("second", cancel.Token));

        Assert.Equal(cancel.Token, failure.CancellationToken);
        Assert.Same(first.ServerTools, chat.Servers);
        Assert.Equal(0, first.Disposals);
        Assert.Equal(1, second.Disposals);
    }

    [Fact]
    public async Task AFailedConnectionNotificationCannotStrandThePreviousSessionAsync()
    {
        var first = new ToolSessionFixture("first");
        var second = new ToolSessionFixture("second");
        await using (var chat = new ChatSession(this, DesktopFixture.Inputs, (path, _) =>
            Task.FromResult<IMcpSession>(path == "first" ? first : second)))
        {
            await chat.ConnectAsync("first", default);
            _failNotifications = true;
            await chat.ConnectAsync("second", default);

            Assert.Same(second.ServerTools, chat.Servers);
            Assert.Equal(1, first.Disposals);
            Assert.Equal(0, second.Disposals);
        }
        Assert.Equal(1, second.Disposals);
    }

    [Fact]
    public async Task OldConnectionCloseErrorAppearsAsAWarningBesideTheNewServerAsync()
    {
        var first = new ToolSessionFixture("first") { CloseError = new InvalidOperationException("sensitive detail") };
        var second = new ToolSessionFixture("second");
        var desktop = new DesktopFixture { Path = "first" };
        await using (var model = DesktopFixture.Create(feedback => new ChatSession(feedback, DesktopFixture.Inputs,
            (path, _) => Task.FromResult<IMcpSession>(path == "first" ? first : second)), desktop,
            new SynchronizationContext()))
        {
            await model.Connect.ExecuteAsync();
            desktop.Path = "second";
            await model.Connect.ExecuteAsync();

            Assert.True(model.ConnectionsOpen);
            Assert.Equal("second", Assert.Single(model.Servers).Name);
            Assert.Empty(model.Transcript.Entries.OfType<ChatMessage>());
            var logs = model.Transcript.Entries.OfType<RunLogViewModel>();
            var warning = Assert.Single(logs.SelectMany(log => log.Activity));
            Assert.Contains("previous", warning.Summary);
            Assert.DoesNotContain("sensitive detail", warning.Summary);
            Assert.Equal(1, first.Disposals);
            Assert.Equal(0, second.Disposals);
        }
        Assert.Equal(1, second.Disposals);
    }

    void IChatFeedback.ContextMeasured(ContextBudget budget) { }

    void IChatFeedback.Report(string label, string? summary, string trace)
    {
        if (_failNotifications && label == "MCP connected")
        {
            throw new InvalidOperationException("Feedback failed");
        }
    }

    Task<string> IChatFeedback.AskAsync(string question, CancellationToken token) => throw new NotSupportedException();

    private bool _failNotifications;
}
