using Microsoft.Extensions.Configuration.Memory;
using SimpleAgent.Hosting;
using Xunit;

namespace SimpleAgent.Tests;

public sealed class CliTests
{
    [Fact]
    public async Task HelpAndOfflineDemoRunThroughTheEntryPointAsync()
    {
        Assert.Equal(0, await RunAsync([]));
        Assert.Equal(0, await RunAsync(["--help"]));
        Assert.Equal(0, await RunAsync(["demo", "--plain"]));
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("fixture", "bogus", null)]
    [InlineData("fixture", "0", null)]
    [InlineData("fixture", null, "601")]
    [InlineData(null, "21", null)]
    public async Task InvalidLiveSettingsReturnSetupExitCodeAsync(string? key, string? turns, string? timeout)
    {
        string missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Assert.Equal(2, await RunAsync(["ask", "Hello", "--file", missing], key, turns, timeout));
    }

    [Fact]
    public async Task MissingDocumentAndInvalidCommandHaveDistinctExitCodesAsync()
    {
        string missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Assert.Equal(1, await RunAsync(["ask", "Read the file.", "--file", missing]));
        Assert.Equal(2, await RunAsync(["unknown"]));
    }

    [Fact]
    public async Task MissingAndInvalidMcpConfigsReturnSetupExitCodeAsync()
    {
        string missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Assert.Equal(2, await RunAsync(["ask", "Hello", "--mcp-config", missing]));
        Assert.Equal(2, await RunAsync(["ask", "Hello", "--mcp-config"]));

        string path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, """{"mcpServers":{"bad":{"url":"file:///tmp/server"}}}""");
            Assert.Equal(2, await RunAsync(["ask", "Hello", "--mcp-config", path]));
            await File.WriteAllTextAsync(path, """
                {
                  "mcpServers": {
                    "bad": {
                      "url": "https://example.com",
                      "headers": {"Authorization": "Bearer ${UNSET_MCP_TOKEN}"}
                    }
                  }
                }
                """);
            Assert.Equal(2, await RunAsync(["ask", "Hello", "--mcp-config", path]));
            await File.WriteAllTextAsync(path, "{");
            Assert.Equal(2, await RunAsync(["ask", "Hello", "--mcp-config", path]));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static Task<int> RunAsync(string[] arguments, string? key = "fixture",
        string? turns = null, string? timeout = null)
    {
        var settings = new Dictionary<string, string?> { ["OPENAI_API_KEY"] = key, ["NO_COLOR"] = "1" };
        if (turns is not null)
        {
            settings["SimpleAgent:MaxTurns"] = turns;
        }

        if (timeout is not null)
        {
            settings["SimpleAgent:TimeoutSeconds"] = timeout;
        }

        var source = new MemoryConfigurationSource { InitialData = settings };
        return Program.RunAsync(arguments, command => Composition.Build(command, source));
    }
}
