using SimpleAgent.Models.Runs;
using Xunit;

namespace SealBot.Tests;

public sealed class ResearchModeTests
{
    [Fact]
    public async Task ModeIsExclusiveAndLockedWhileAQuestionIsPendingAsync()
    {
        var chat = new ChatFixture { Clarify = true };
        await using var model = chat.CreateModel(new DesktopFixture());
        Assert.True(model.SingleMode);
        model.AutoMode = true;
        Assert.False(model.SingleMode);
        Assert.Equal(ResearchMode.Auto, chat.Mode);
        model.WorkflowMode = true;
        Assert.False(model.AutoMode);
        model.TeamMode = true;
        Assert.Equal(ResearchMode.Team, chat.Mode);
        model.Draft = "Check this";
        var send = model.Send.ExecuteAsync();
        await chat.Asked.Task.WaitAsync(_requestTimeout);
        model.SingleMode = true;
        Assert.True(model.TeamMode);
        Assert.False(model.ManageMemory.CanExecute(null));
        Assert.False(model.ManageLibrary.CanExecute(null));
        Assert.True(model.ManageTasks.CanExecute(null));
        await model.Stop.ExecuteAsync();
        await send;
        model.SingleMode = true;
        Assert.True(model.SingleMode);
    }

    private static readonly TimeSpan _requestTimeout = TimeSpan.FromSeconds(5);
}
