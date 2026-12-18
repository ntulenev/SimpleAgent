using Xunit;

namespace SealBot.Tests;

public sealed class ConversationViewModelTests
{
    [Fact]
    public async Task OnlyOneNonBlankReplyCompletesThePendingQuestionAsync()
    {
        var model = new ConversationState();
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        model.Begin();
        model.RequestReply(pending);
        Assert.True(model.Waiting);
        Assert.False(model.TryReply("  "));
        Assert.True(model.TryReply("blue"));
        Assert.False(model.TryReply("red"));
        Assert.Equal("blue", await pending.Task);
        Assert.False(model.Waiting);
        model.Complete();
        Assert.Equal("Ready", model.Status);
    }

    [Fact]
    public void StoppingPreventsASecondRunAndLateRepliesUntilCompletion()
    {
        var model = new ConversationState();
        model.PrepareConnection();
        var token = model.Begin();
        Assert.True(model.Connecting);
        Assert.Throws<InvalidOperationException>(() => model.Begin());
        model.Cancel();
        Assert.True(token.IsCancellationRequested);
        Assert.False(model.TryReply("late"));
        Assert.Equal("Stopping…", model.Status);
        model.Complete();
        Assert.False(model.Busy);
        Assert.False(model.Connecting);
        Assert.False(model.Begin().IsCancellationRequested);
        model.Complete();
    }

    [Fact]
    public void AttachmentsKeepTheirOrderAndIgnoreDuplicateWindowsPaths()
    {
        var model = new ConversationState();
        model.Attach(["a.txt", "B.pdf", "A.txt"]);
        var original = model.Paths;
        model.Attach(["b.pdf", "c.csv"]);
        Assert.Equal(["a.txt", "B.pdf", "c.csv"], model.Paths);
        model.Remove("B.pdf");
        Assert.Equal(["a.txt", "c.csv"], model.Paths);
        model.ClearFiles();
        Assert.Empty(model.Paths);
        Assert.Equal(["a.txt", "B.pdf"], original);
    }
}
