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

namespace SimpleAgent.Tests;

public sealed partial class RunTests
{
    [Fact]
    public async Task DiscoversAllowedMcpToolsAndReturnsCallResultsThroughResponsesAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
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

    private sealed class McpFixture : IAsyncDisposable
    {
        public McpFixture()
        {
            using var port = new TcpListener(IPAddress.Loopback, 0);
            port.Start();
            int number = ((IPEndPoint)port.LocalEndpoint).Port;
            port.Stop();

            Url = $"http://localhost:{number}/";
            _listener.Prefixes.Add(Url);
            _listener.Start();
            _loop = ServeAsync();
        }

        public async ValueTask DisposeAsync()
        {
            _listener.Close();
            await _loop;
        }

        private async Task ServeAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
                {
                    break;
                }

                using var response = context.Response;
                if (context.Request.HttpMethod != "POST")
                {
                    response.StatusCode = 405;
                    continue;
                }

                Authorization.Enqueue(context.Request.Headers["Authorization"]);
                using var request = await JsonDocument.ParseAsync(context.Request.InputStream);
                var body = request.RootElement;
                if (!body.TryGetProperty("id", out var id))
                {
                    response.StatusCode = 202;
                    continue;
                }

                string? method = body.GetProperty("method").GetString();
                object? result = method switch
                {
                    "initialize" => new
                    {
                        protocolVersion = "2025-11-25",
                        capabilities = new { tools = new { } },
                        serverInfo = new { name = "Orders fixture", version = "1" }
                    },
                    "tools/list" => new { tools = new[] { Tool("echo.order"), Tool("hidden") } },
                    "tools/call" => CallTool(body.GetProperty("params")),
                    _ => null
                };
                object envelope = result is null
                    ? new { jsonrpc = "2.0", id, error = new { code = -32601, message = "Method not found" } }
                    : new { jsonrpc = "2.0", id, result };
                byte[] json = JsonSerializer.SerializeToUtf8Bytes(envelope);
                response.ContentType = "application/json";
                response.ContentLength64 = json.Length;
                await response.OutputStream.WriteAsync(json);
            }
        }

        private static object Tool(string name) => new
        {
            name,
            description = "Return the order number.",
            inputSchema = new { type = "object", properties = new { order = new { type = "integer" } } }
        };

        private object CallTool(JsonElement parameters)
        {
            string name = parameters.GetProperty("name").GetString()!;
            int order = parameters.GetProperty("arguments").GetProperty("order").GetInt32();
            Calls.Enqueue((name, order));
            return order == 0
                ? new { content = new[] { new { type = "text", text = "fixture-mcp-token" } }, isError = true }
                : new { content = Array.Empty<object>(), structuredContent = new { order } };
        }

        public string Url { get; }
        public ConcurrentQueue<(string Name, int Order)> Calls { get; } = new();
        public ConcurrentQueue<string?> Authorization { get; } = new();
        private readonly HttpListener _listener = new();
        private readonly Task _loop;
    }
}
