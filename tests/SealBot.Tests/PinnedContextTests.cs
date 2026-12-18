using Xunit;

namespace SealBot.Tests;

public sealed class PinnedContextTests
{
    [Fact]
    public async Task ManualCommandNeverCallsProviderAndPreservesDraftFilesAsync()
    {
        var session = new ChatFixture();
        await using var model = session.CreateModel(new DesktopFixture());
        model.Draft = "/compact";
        await model.Send.ExecuteAsync();
        Assert.Empty(session.Requests);
        model.Draft = "Keep this";
        await model.Send.ExecuteAsync();
        session.LocalFiles = [new ChatFile("input.txt", [1])];
        model.Draft = "/compact";
        await model.Send.ExecuteAsync();
        Assert.Single(session.Requests);
        Assert.Contains("Keep this", session.Restored);
        Assert.Single(session.LocalFiles);
        Assert.Empty(model.Draft);
    }

    [Fact]
    public async Task PinningReplaysExactPairAndRejectsOversizeOrStaleSelectionsAsync()
    {
        var session = new ChatFixture { AutoCompactPercent = 0 };
        await using var model = session.CreateModel(new DesktopFixture());
        foreach (var question in new[] { "Start", "Hidden detail", "Three", "Four", "Five", "Six" })
        {
            model.Draft = question;
            await model.Send.ExecuteAsync();
        }
        var target = model.ContextItems[1];
        await model.TogglePin.ExecuteAsync(target);
        Assert.True(model.ContextItems[1].Pinned);
        Assert.Contains("Hidden detail", session.Restored);
        Assert.Contains("\"pinned\":2", session.Restored);
        model.Draft = new string('x', 5000);
        await model.Send.ExecuteAsync();
        var original = session.Restored;
        await model.TogglePin.ExecuteAsync(model.ContextItems[^1]);
        Assert.Contains("4,000", model.ContextNotice);
        Assert.Equal(original, session.Restored);
        await model.TogglePin.ExecuteAsync(model.ContextItems[1]);
        Assert.False(model.ContextItems[1].Pinned);
        Assert.DoesNotContain("\"pinned\"", session.Restored);
        await model.NewChat.ExecuteAsync();
        model.Draft = "Different chat";
        await model.Send.ExecuteAsync();
        await model.TogglePin.ExecuteAsync(target);
        Assert.False(Assert.Single(model.ContextItems).Pinned);
        Assert.Equal(8, session.Requests.Count);
    }
}
