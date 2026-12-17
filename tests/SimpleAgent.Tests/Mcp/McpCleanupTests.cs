using Microsoft.Extensions.Options;
using SimpleAgent.Mcp;
using Xunit;

namespace SimpleAgent.Tests;

[Trait("Category", "Mcp")]
public sealed class McpCleanupTests
{
    [Fact]
    public async Task ManualSessionsValidateBeforeCreatingTransportAsync()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => McpToolSession.OpenAsync(null!, default));
        await Assert.ThrowsAsync<ArgumentException>(() => McpToolSession.OpenAsync(
            Options.Create(new McpOptions()), default));
        var settings = new McpOptions { Servers = new() { ["offline"] = null } };
        await Assert.ThrowsAsync<ArgumentException>(() => McpToolSession.OpenAsync(
            Options.Create(settings), () => throw new InvalidOperationException(), default));
        settings.Servers["offline"] = new McpServerOptions();
        await Assert.ThrowsAsync<ArgumentException>(() => McpToolSession.OpenAsync(Options.Create(settings), default));
    }

    [Fact]
    public async Task FailedSecondDiscoveryKeepsItsCauseWhenTransportCleanupAlsoFailsAsync()
    {
        await using var server = new McpFixture();
        var endpoint = new Uri(server.Url);
        var options = new McpOptions
        {
            Servers = new()
            {
                ["first"] = new McpServerOptions { Url = endpoint, Tools = ["echo.order"] },
                ["second"] = new McpServerOptions { Url = endpoint, Tools = ["missing"] }
            }
        };
        var handler = new FailingCloseHandler();

        var failure = await Assert.ThrowsAsync<ArgumentException>(() =>
            McpToolSession.OpenAsync(Options.Create(options), () => handler, default));

        Assert.Contains("second", failure.Message);
        Assert.DoesNotContain("HTTP cleanup failed", failure.Message);
        Assert.IsType<IOException>(failure.Data["McpToolSession.CleanupError"]);
        Assert.Equal(1, handler.Disposals);
    }

    [Fact]
    public async Task CancellationSurvivesTransportCleanupFailureAsync()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var options = new McpOptions
        {
            Servers = new() { ["offline"] = new McpServerOptions { Url = new Uri("http://localhost/") } }
        };
        var handler = new FailingCloseHandler();

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            McpToolSession.OpenAsync(Options.Create(options), () => handler, cancel.Token));

        Assert.Equal(cancel.Token, failure.CancellationToken);
        Assert.IsType<IOException>(failure.Data["McpToolSession.CleanupError"]);
        Assert.Equal(1, handler.Disposals);
    }
}
