using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SimpleAgent.Hosting;
using SimpleAgent.Mcp;
using Xunit;
using static SimpleAgent.Tests.ResponseFrames;

namespace SimpleAgent.Tests;

[Trait("Category", "Mcp")]
public sealed class McpRunTests
{
    [Fact]
    public async Task ServerPolicyOverridesReadOnlyHintAsync()
    {
        await using var server = new McpFixture();
        var options = new McpOptions
        {
            Servers = new() { ["orders"] = new McpServerOptions { Url = new Uri(server.Url), RequireApproval = true } }
        };
        await using var tools = await McpToolSession.OpenAsync(Options.Create(options), default);
        Assert.NotEmpty(tools.Definitions);
        Assert.All(tools.Definitions, definition => Assert.True(definition.RequiresApproval));
    }

    [Fact]
    public async Task DiscoversAllowedMcpToolsAndReturnsCallResultsThroughResponsesAsync()
    {
        using var deadline = new CancellationTokenSource(_mcpTimeout);
        var token = deadline.Token;
        await using var server = new McpFixture();
        string configPath = Path.GetTempFileName();
        const string modelTool = "mcp_1_orders_echo_order";
        const string credential = "fixture-mcp-token";
        try
        {
            await File.WriteAllTextAsync(configPath, $$"""
                {
                  "mcpServers": {
                    "orders": {
                      "url": "{{server.Url}}",
                      "headers": {"Authorization": "Bearer ${FIXTURE_MCP_TOKEN}"},
                      "tools": ["echo.order"]
                    }
                  }
                }
                """, token);
            var command = Command.Parse(["ask", "--no-web", "--mcp-config", configPath, "Look up order 1042."]);
            using var host = Composition.Build(command, new MemoryConfigurationSource
            {
                InitialData = new Dictionary<string, string?>
                {
                    ["OPENAI_API_KEY"] = "fixture",
                    ["FIXTURE_MCP_TOKEN"] = credential
                }
            });
            await host.StartAsync(token);
            await using var tools = await McpToolSession.OpenAsync(
                host.Services.GetRequiredService<IOptions<McpOptions>>(), token);
            var model = new ScriptedHandler(
                Complete("first",
                    Call("success", modelTool, """{"order":1042}"""),
                    Call("error", modelTool, """{"order":0}"""),
                    Call("invalid", modelTool, "[]")),
                Complete("second", Message("Order 1042.")));
            using var session = new Session(model);

            var result = await session.ConsoleSession.RunAsync(command, token, tools);

            Assert.Equal(3, result.Executions.Count());
            var definitions = model.Requests[0].GetProperty("tools").EnumerateArray().ToArray();
            Assert.Contains(definitions, tool => tool.GetProperty("name").GetString() == "calculator");
            Assert.DoesNotContain(definitions, tool => tool.GetProperty("name").GetString()!.Contains("hidden"));
            var definition = Assert.Single(definitions, tool => tool.GetProperty("name").GetString() == modelTool);
            Assert.False(definition.GetProperty("strict").GetBoolean());
            Assert.Equal("integer", definition.GetProperty("parameters").GetProperty("properties")
                .GetProperty("order").GetProperty("type").GetString());

            var outputs = model.Requests[1].GetProperty("input");
            Assert.Equal("success", outputs[0].GetProperty("call_id").GetString());
            Assert.Equal("""{"order":1042}""", outputs[0].GetProperty("output").GetString());
            Assert.Contains("MCP tool reported an error", outputs[1].GetProperty("output").GetString());
            Assert.Contains("must be a JSON object", outputs[2].GetProperty("output").GetString());
            Assert.Equal([("echo.order", 1042), ("echo.order", 0)], server.Calls);
            Assert.All(server.Authorization, value => Assert.Equal("Bearer " + credential, value));
            Assert.DoesNotContain(credential, string.Concat(model.Requests));
            Assert.DoesNotContain(credential, session.Output.ToString());
            Assert.DoesNotContain(configPath, session.Output.ToString());
        }
        finally
        {
            File.Delete(configPath);
        }
    }

    private static readonly TimeSpan _mcpTimeout = TimeSpan.FromSeconds(15);
}
