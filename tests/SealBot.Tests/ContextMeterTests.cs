using SimpleAgent.Models.Runs;
using Xunit;

namespace SealBot.Tests;

public sealed class ContextMeterTests
{
    [Fact]
    public async Task BudgetFollowsTheActiveChatAsync()
    {
        var session = new ChatFixture();
        await using var model = session.CreateModel(new DesktopFixture());
        Assert.False(model.Meter.Visible);
        var observer = session.Feedback;
        observer.ContextMeasured(new ContextBudget(250, 50, 600, 2, false));
        Assert.Equal(0.5, model.Meter.Fill);
        Assert.Contains("2 messages removed", model.Meter.Detail);
        observer.ContextMeasured(new ContextBudget(700, 50, 600, 0, true));
        Assert.Equal(1, model.Meter.Fill);
        Assert.Contains("visible only", model.Meter.Label);
        observer.ContextMeasured(new ContextBudget(50, 50, null, 0, true));
        Assert.False(model.Meter.HasWindow);
        Assert.DoesNotContain("%", model.Meter.Label);
        Assert.Contains("unknown", model.Meter.Detail);
        await model.NewChat.ExecuteAsync();
        Assert.False(model.Meter.Visible);
    }
}
