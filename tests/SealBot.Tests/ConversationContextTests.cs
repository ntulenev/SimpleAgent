using SimpleAgent.Models.Runs;
using Xunit;

namespace SealBot.Tests;

public sealed class ConversationContextTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(80, true)]
    public async Task ReplacesContinuationOnlyWhenEnabledAsync(int threshold, bool enabled)
    {
        var session = new ChatFixture { AutoCompactPercent = threshold };
        await using var model = session.CreateModel(new DesktopFixture());
        model.Draft = "Audit the January budget";
        await model.Send.ExecuteAsync();
        model.Draft = string.Concat(Enumerable.Repeat("padding ", 3000));
        await model.Send.ExecuteAsync();
        session.Feedback.ContextMeasured(new ContextBudget(3100, 1024, 4096, 0, false));
        model.Draft = "Continue";
        await model.Send.ExecuteAsync();
        Assert.Equal(3, session.Requests.Count);
        Assert.Equal(enabled, session.Restored is not null);
        if (enabled)
        {
            Assert.Contains("January", session.Restored);
        }
        Assert.Equal("Continue", session.Requests[^1].Text);
    }

    [Fact]
    public void CompactsOncePerPrefixAndLeavesShortChatsAlone()
    {
        var context = new ConversationContext();
        context.Complete("First", "answer");
        context.Complete("Next", "answer");
        Assert.Null(context.Prepare("continue", null, 80));
        var last = new ContextBudget(3000, 1024, 4096, 0, true);
        var replay = context.Prepare("continue", last, 80);
        Assert.NotNull(replay);
        context.Install(replay);
        Assert.Null(context.Prepare("continue", last, 80));
        Assert.Equal(2, context.Through);
    }
}
