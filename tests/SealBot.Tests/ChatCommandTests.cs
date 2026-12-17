using Xunit;

namespace SealBot.Tests;

public sealed class ChatCommandTests
{
    [Fact]
    public async Task ClosingDrainsAndDisposesEvenWhenCancellationCallbackThrowsAsync()
    {
        var chat = new ChatFixture { Clarify = true, FailCancellation = true };
        var model = chat.CreateModel(new DesktopFixture());
        model.Draft = "Question";
        var run = model.Send.ExecuteAsync();
        await chat.Asked.Task.WaitAsync(_commandTimeout);
        var error = await Assert.ThrowsAsync<AggregateException>(() =>
            model.DisposeAsync().AsTask().WaitAsync(_commandTimeout));
        Assert.Equal("Cancellation failed", Assert.Single(error.InnerExceptions).Message);
        await run.WaitAsync(_commandTimeout);
        Assert.True(chat.DisposedAfterReply);
        Assert.Equal(1, chat.Disposals);
    }

    [Fact]
    public async Task DraftCommandsShareOneGuardAndSendASnapshotAsync()
    {
        var chat = new ChatFixture();
        await using var model = chat.CreateModel(new DesktopFixture { Files = ["a.txt", "B.pdf", "A.txt"] });
        Assert.True(model.ShowExamples);
        Assert.False(model.Send.CanExecute(null));
        model.UseExample.Execute("  Check  ");
        model.UseExample.Execute("Replace");
        Assert.Equal("  Check  ", model.Draft);
        model.Attach.Execute(null);
        Assert.Equal(2, model.Files.Count);
        bool focused = false;
        model.FocusRequested += select => focused = !select;
        model.RemoveFile.Execute(model.Files[0]);
        Assert.True(focused);
        Assert.True(model.ShowDraftHint);
        await model.Send.ExecuteAsync();
        var request = Assert.Single(chat.Requests);
        Assert.Equal("Check", request.Text);
        Assert.Equal(["B.pdf"], request.Files);
        Assert.Empty(model.Files);
        Assert.Empty(model.Draft);
        Assert.False(model.Welcome);
        var messages = model.Transcript.Entries.OfType<ChatMessage>().ToArray();
        Assert.Contains("B.pdf", messages[0].Text);
        Assert.Equal("Check", messages[1].Question);
        Assert.Equal("Done", messages[1].Text);
        model.Draft = "  ";
        await model.Send.ExecuteAsync();
        Assert.Single(chat.Requests);
        model.SwitchTheme.Execute(null);
        Assert.True(model.Dark);
    }

    [Fact]
    public async Task InvalidInputCannotOpenAClarificationAsync()
    {
        await using var model = new ChatFixture().CreateModel(new DesktopFixture());
        await Assert.ThrowsAsync<ArgumentNullException>("question", () => model.AskAsync(null!, default));
        Assert.Throws<ArgumentNullException>("label", () => model.Report(null!, null, "trace"));
        Assert.Throws<ArgumentNullException>("trace", () => model.Report("label", null, null!));
        Assert.Empty(model.Transcript.Entries);
        Assert.False(model.Busy);
    }

    [Fact]
    public async Task ClarificationResumesTheSameRequestAndKeepsAllMessagesAsync()
    {
        var chat = new ChatFixture { Clarify = true };
        await using var model = chat.CreateModel(new DesktopFixture());
        model.ToggleConnections.Execute(null);
        model.Draft = "Plan";
        var run = model.Send.ExecuteAsync();
        try
        {
            await chat.Asked.Task.WaitAsync(_commandTimeout);
            Assert.False(model.ConnectionsOpen);
            Assert.False(model.Thinking);
            Assert.False(model.Attach.CanExecute(null));
            Assert.False(model.NewChat.CanExecute(null));
            Assert.False(model.Connect.CanExecute(null));
            Assert.Equal("Reply", model.SendAction);
            model.Draft = "  ";
            Assert.False(model.Send.CanExecute(null));
            model.Draft = " Sunday ";
            await model.Send.ExecuteAsync();
            await run.WaitAsync(_commandTimeout);
            Assert.Single(chat.Requests);
            Assert.Equal(["Plan", "Which day?", "Sunday", "Sunday"],
                model.Transcript.Entries.OfType<ChatMessage>().Select(message => message.Text));
            Assert.Equal("Ready", model.Status);
        }
        finally
        {
            model.Stop.Execute(null);
        }
    }

    [Fact]
    public async Task CancellationWhileWaitingRestoresInputAndAllowsNewChatAsync()
    {
        var chat = new ChatFixture { Clarify = true };
        await using var model = chat.CreateModel(new DesktopFixture());
        model.Draft = "Question";
        var run = model.Send.ExecuteAsync();
        await chat.Asked.Task.WaitAsync(_commandTimeout);
        model.Stop.Execute(null);
        await run.WaitAsync(_commandTimeout);
        Assert.False(model.ReadOnly);
        Assert.False(model.Stop.CanExecute(null));
        Assert.Equal("Run stopped.", model.Transcript.Entries.OfType<ChatMessage>().Last().Text);
        model.NewChat.Execute(null);
        Assert.True(model.Welcome);
        Assert.Empty(model.Transcript.Entries);
        Assert.Equal(1, chat.Resets);
    }

    [Fact]
    public async Task ClosingCancelsBeforeDisposingExactlyOnceAsync()
    {
        var chat = new ChatFixture { Clarify = true };
        var model = chat.CreateModel(new DesktopFixture());
        model.Draft = "Question";
        var run = model.Send.ExecuteAsync();
        await chat.Asked.Task.WaitAsync(_commandTimeout);
        await Task.WhenAll(model.DisposeAsync().AsTask(), model.DisposeAsync().AsTask(), run)
            .WaitAsync(_commandTimeout);
        Assert.True(chat.DisposedAfterReply);
        Assert.Equal(1, chat.Disposals);
        Assert.False(model.NewChat.CanExecute(null));
        Assert.False(model.Send.CanExecute(null));
    }

    [Fact]
    public async Task CancelledPickerAndFailedReconnectKeepExistingToolsAsync()
    {
        var desktop = new DesktopFixture();
        await using var model = new ChatFixture().CreateModel(desktop);
        model.ToggleConnections.Execute(null);
        await model.Connect.ExecuteAsync();
        Assert.True(model.ConnectionsOpen);
        Assert.True(model.NoServers);
        desktop.Path = "valid.json";
        await model.Connect.ExecuteAsync();
        Assert.Equal("MCP · 1", model.ServerCount);
        Assert.Equal("read\nlist", Assert.Single(model.Servers).Tools);
        desktop.Path = "invalid.json";
        await model.Connect.ExecuteAsync();
        var failure = Assert.Single(model.Transcript.Entries.OfType<ChatMessage>());
        Assert.Equal(MessageKind.Error, failure.Kind);
        Assert.True(failure.Connecting);
        Assert.Equal("Bad configuration", failure.Text);
        model.NewChat.Execute(null);
        Assert.Equal("Research", Assert.Single(model.Servers).Name);
        Assert.False(model.ConnectionsOpen);
    }

    private static readonly TimeSpan _commandTimeout = TimeSpan.FromSeconds(10);
}
