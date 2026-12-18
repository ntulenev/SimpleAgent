using Xunit;

namespace SealBot.Tests;

public sealed class ChatCommandGuardTests
{
    [Fact]
    public void MissingCallbacksAreRejectedDuringConstruction()
    {
        Assert.Throws<ArgumentNullException>("execute", () => new ChatCommand((Action<object?>)null!, () => true));
        Assert.Throws<ArgumentNullException>("execute", () => new ChatCommand((Func<object?, Task>)null!, () => true));
        Assert.Throws<ArgumentNullException>("enabled", () => new ChatCommand(_ => { }, null!));
        Assert.Throws<ArgumentNullException>("enabled", () => new ChatCommand(_ => Task.CompletedTask, null!));
    }

    [Fact]
    public async Task SynchronousCommandRechecksAvailabilityAndForwardsTheParameterAsync()
    {
        bool enabled = false;
        object? received = null;
        var command = new ChatCommand(value => received = value, () => enabled);
        await command.ExecuteAsync("blocked");
        Assert.Null(received);
        enabled = true;
        await command.ExecuteAsync("allowed");
        Assert.Equal("allowed", received);
    }
}
